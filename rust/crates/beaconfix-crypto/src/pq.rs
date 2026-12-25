use aes_gcm::{
    aead::{Aead, KeyInit, Payload},
    Aes256Gcm, Nonce as AesNonce,
};
use argon2::{Algorithm, Argon2, Params, Version};
use base64::{engine::general_purpose::URL_SAFE_NO_PAD, Engine as _};
use chacha20poly1305::{XChaCha20Poly1305, XNonce};
use ed25519_dalek::{Signature as EdSignature, Signer as _, SigningKey, Verifier as _, VerifyingKey};
use fips203::ml_kem_1024;
use fips203::traits::{Decaps, Encaps, KeyGen as KemKeyGen, SerDes as KemSerDes};
use fips204::ml_dsa_87;
use fips204::traits::{SerDes as DsaSerDes, Signer as DsaSigner, Verifier as DsaVerifier};
use hkdf::Hkdf;
use rand::rngs::OsRng;
use rand::RngCore;
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha512};
use subtle::ConstantTimeEq;
use thiserror::Error;
use x25519_dalek::{PublicKey as X25519Public, StaticSecret as X25519Secret};
use zeroize::{Zeroize, ZeroizeOnDrop, Zeroizing};

#[derive(Debug, Error)]
pub enum CryptoError {
    #[error("invalid key length")]
    InvalidKeyLength,
    #[error("invalid encoding")]
    InvalidEncoding,
    #[error("kem operation failed")]
    KemFailed,
    #[error("signature generation failed")]
    SignFailed,
    #[error("signature verification failed")]
    VerifyFailed,
    #[error("encryption failed")]
    EncryptFailed,
    #[error("decryption or authentication failed")]
    DecryptFailed,
    #[error("password kdf failed")]
    KdfFailed,
    #[error("protocol error: {0}")]
    Protocol(String),
}

pub const SIG_CONTEXT: &[u8] = b"bf-hybrid-sig-v4";

#[derive(Clone, Zeroize, ZeroizeOnDrop)]
pub struct MasterKey512([u8; 64]);

impl MasterKey512 {
    pub fn generate() -> Self {
        let mut bytes = [0u8; 64];
        OsRng.fill_bytes(&mut bytes);
        Self(bytes)
    }

    pub fn from_bytes(bytes: [u8; 64]) -> Self {
        Self(bytes)
    }

    pub fn from_hex(s: &str) -> Result<Self, CryptoError> {
        let raw = hex::decode(s.trim()).map_err(|_| CryptoError::InvalidEncoding)?;
        let arr: [u8; 64] = raw.try_into().map_err(|_| CryptoError::InvalidKeyLength)?;
        Ok(Self(arr))
    }

    pub fn from_b64u(s: &str) -> Result<Self, CryptoError> {
        let raw = URL_SAFE_NO_PAD
            .decode(s.trim().trim_end_matches('='))
            .map_err(|_| CryptoError::InvalidEncoding)?;
        let arr: [u8; 64] = raw.try_into().map_err(|_| CryptoError::InvalidKeyLength)?;
        Ok(Self(arr))
    }

    pub fn to_hex(&self) -> Zeroizing<String> {
        Zeroizing::new(hex::encode(self.0))
    }

    pub fn to_b64u(&self) -> Zeroizing<String> {
        Zeroizing::new(URL_SAFE_NO_PAD.encode(self.0))
    }

    pub fn as_bytes(&self) -> &[u8; 64] {
        &self.0
    }

    /// Derive two independent 256-bit AEAD subkeys using HKDF-SHA-512.
    fn derive_cascade_keys(
        &self,
        context_aad: &[u8],
    ) -> (Zeroizing<[u8; 32]>, Zeroizing<[u8; 32]>) {
        let hk = Hkdf::<Sha512>::new(Some(b"bf-cascade-v4"), &self.0);
        let mut okm = Zeroizing::new([0u8; 64]);
        let info = [b"aead-subkeys:".as_slice(), context_aad].concat();
        hk.expand(&info, okm.as_mut())
            .expect("64 bytes fits HKDF-SHA-512");
        let mut k1 = Zeroizing::new([0u8; 32]);
        let mut k2 = Zeroizing::new([0u8; 32]);
        k1.copy_from_slice(&okm[..32]);
        k2.copy_from_slice(&okm[32..]);
        (k1, k2)
    }
}

/// Dual-layer cascade AEAD: inner XChaCha20-Poly1305 + outer AES-256-GCM,
/// keyed from a 512-bit master key via HKDF-SHA-512.
/// Wire format: [24-byte xchacha nonce][12-byte aes-gcm nonce][outer ciphertext+tag].
pub fn cascade_encrypt(
    master: &MasterKey512,
    plaintext: &[u8],
    aad: &[u8],
) -> Result<Vec<u8>, CryptoError> {
    let (k_inner, k_outer) = master.derive_cascade_keys(aad);

    let mut xnonce_bytes = [0u8; 24];
    let mut anonce_bytes = [0u8; 12];
    OsRng.fill_bytes(&mut xnonce_bytes);
    OsRng.fill_bytes(&mut anonce_bytes);

    let inner_cipher = XChaCha20Poly1305::new_from_slice(k_inner.as_ref())
        .map_err(|_| CryptoError::InvalidKeyLength)?;
    let inner_ct = inner_cipher
        .encrypt(
            XNonce::from_slice(&xnonce_bytes),
            Payload {
                msg: plaintext,
                aad,
            },
        )
        .map_err(|_| CryptoError::EncryptFailed)?;

    let mut outer_aad = Vec::with_capacity(24 + aad.len());
    outer_aad.extend_from_slice(&xnonce_bytes);
    outer_aad.extend_from_slice(aad);

    let outer_cipher =
        Aes256Gcm::new_from_slice(k_outer.as_ref()).map_err(|_| CryptoError::InvalidKeyLength)?;
    let outer_ct = outer_cipher
        .encrypt(
            AesNonce::from_slice(&anonce_bytes),
            Payload {
                msg: &inner_ct,
                aad: &outer_aad,
            },
        )
        .map_err(|_| CryptoError::EncryptFailed)?;

    let mut out = Vec::with_capacity(24 + 12 + outer_ct.len());
    out.extend_from_slice(&xnonce_bytes);
    out.extend_from_slice(&anonce_bytes);
    out.extend_from_slice(&outer_ct);
    Ok(out)
}

pub fn cascade_decrypt(
    master: &MasterKey512,
    blob: &[u8],
    aad: &[u8],
) -> Result<Zeroizing<Vec<u8>>, CryptoError> {
    if blob.len() < 24 + 12 + 16 {
        return Err(CryptoError::DecryptFailed);
    }
    let xnonce_bytes = &blob[..24];
    let anonce_bytes = &blob[24..36];
    let outer_ct = &blob[36..];

    let (k_inner, k_outer) = master.derive_cascade_keys(aad);

    let mut outer_aad = Vec::with_capacity(24 + aad.len());
    outer_aad.extend_from_slice(xnonce_bytes);
    outer_aad.extend_from_slice(aad);

    let outer_cipher =
        Aes256Gcm::new_from_slice(k_outer.as_ref()).map_err(|_| CryptoError::InvalidKeyLength)?;
    let inner_ct = outer_cipher
        .decrypt(
            AesNonce::from_slice(anonce_bytes),
            Payload {
                msg: outer_ct,
                aad: &outer_aad,
            },
        )
        .map_err(|_| CryptoError::DecryptFailed)?;

    let inner_cipher = XChaCha20Poly1305::new_from_slice(k_inner.as_ref())
        .map_err(|_| CryptoError::InvalidKeyLength)?;
    let pt = inner_cipher
        .decrypt(
            XNonce::from_slice(xnonce_bytes),
            Payload {
                msg: &inner_ct,
                aad,
            },
        )
        .map_err(|_| CryptoError::DecryptFailed)?;

    Ok(Zeroizing::new(pt))
}

/// Derive a 512-bit key from password + salt using Argon2id.
pub fn derive_key_512(password: &str, salt: &[u8]) -> Result<MasterKey512, CryptoError> {
    let params = Params::new(65_536, 3, 2, Some(64)).map_err(|_| CryptoError::KdfFailed)?;
    let argon2 = Argon2::new(Algorithm::Argon2id, Version::V0x13, params);
    let mut out = [0u8; 64];
    argon2
        .hash_password_into(password.as_bytes(), salt, &mut out)
        .map_err(|_| CryptoError::KdfFailed)?;
    Ok(MasterKey512(out))
}

pub fn hash_password(password: &str) -> Result<String, CryptoError> {
    let mut salt = [0u8; 16];
    OsRng.fill_bytes(&mut salt);
    let key = derive_key_512(password, &salt)?;
    Ok(format!(
        "argon2id$v1${}${}",
        URL_SAFE_NO_PAD.encode(salt),
        URL_SAFE_NO_PAD.encode(key.as_bytes())
    ))
}

pub fn verify_password(password: &str, encoded: &str) -> bool {
    let parts: Vec<&str> = encoded.split('$').collect();
    if parts.len() != 4 || parts[0] != "argon2id" || parts[1] != "v1" {
        return false;
    }
    let Ok(salt) = URL_SAFE_NO_PAD.decode(parts[2]) else {
        return false;
    };
    let Ok(expected) = URL_SAFE_NO_PAD.decode(parts[3]) else {
        return false;
    };
    let Ok(derived) = derive_key_512(password, &salt) else {
        return false;
    };
    derived.as_bytes().ct_eq(&expected).into()
}

// --- Hybrid Post-Quantum KEM: ML-KEM-1024 (FIPS 203) + X25519 ---

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct HybridKemPublicKey {
    pub ml_kem_ek_b64: String,
    pub x25519_pk_b64: String,
}

impl HybridKemPublicKey {
    pub fn canonical_bytes(&self) -> Vec<u8> {
        let mut out = Vec::with_capacity(self.ml_kem_ek_b64.len() + self.x25519_pk_b64.len() + 2);
        out.extend_from_slice(self.ml_kem_ek_b64.as_bytes());
        out.push(b'|');
        out.extend_from_slice(self.x25519_pk_b64.as_bytes());
        out
    }
}

#[derive(Clone, Serialize, Deserialize, Zeroize, ZeroizeOnDrop)]
pub struct HybridKemSecretKey {
    ml_kem_dk_b64: String,
    x25519_sk_b64: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct HybridKemCiphertext {
    pub ml_kem_ct_b64: String,
    pub x25519_epk_b64: String,
}

impl HybridKemCiphertext {
    pub fn canonical_bytes(&self) -> Vec<u8> {
        let mut out = Vec::with_capacity(self.ml_kem_ct_b64.len() + self.x25519_epk_b64.len() + 2);
        out.extend_from_slice(self.ml_kem_ct_b64.as_bytes());
        out.push(b'|');
        out.extend_from_slice(self.x25519_epk_b64.as_bytes());
        out
    }
}

pub fn hybrid_kem_keygen() -> Result<(HybridKemPublicKey, HybridKemSecretKey), CryptoError> {
    let (ek, dk) = ml_kem_1024::KG::try_keygen().map_err(|_| CryptoError::KemFailed)?;
    let x_sk = X25519Secret::random_from_rng(OsRng);
    let x_pk = X25519Public::from(&x_sk);

    Ok((
        HybridKemPublicKey {
            ml_kem_ek_b64: URL_SAFE_NO_PAD.encode(ek.into_bytes()),
            x25519_pk_b64: URL_SAFE_NO_PAD.encode(x_pk.as_bytes()),
        },
        HybridKemSecretKey {
            ml_kem_dk_b64: URL_SAFE_NO_PAD.encode(dk.into_bytes()),
            x25519_sk_b64: URL_SAFE_NO_PAD.encode(x_sk.to_bytes()),
        },
    ))
}

pub fn hybrid_kem_encapsulate(
    pk: &HybridKemPublicKey,
) -> Result<(HybridKemCiphertext, MasterKey512), CryptoError> {
    let ek_raw = URL_SAFE_NO_PAD
        .decode(&pk.ml_kem_ek_b64)
        .map_err(|_| CryptoError::InvalidEncoding)?;
    let ek_arr: [u8; ml_kem_1024::EK_LEN] = ek_raw
        .try_into()
        .map_err(|_| CryptoError::InvalidKeyLength)?;
    let ek = ml_kem_1024::EncapsKey::try_from_bytes(ek_arr).map_err(|_| CryptoError::KemFailed)?;
    let (ssk, ct) = ek.try_encaps().map_err(|_| CryptoError::KemFailed)?;

    let xpk_raw = URL_SAFE_NO_PAD
        .decode(&pk.x25519_pk_b64)
        .map_err(|_| CryptoError::InvalidEncoding)?;
    let xpk_arr: [u8; 32] = xpk_raw
        .try_into()
        .map_err(|_| CryptoError::InvalidKeyLength)?;
    let peer_xpk = X25519Public::from(xpk_arr);

    let eph_sk = X25519Secret::random_from_rng(OsRng);
    let eph_pk = X25519Public::from(&eph_sk);
    let x_ss = eph_sk.diffie_hellman(&peer_xpk);

    let combined = combine_kem_secrets(&ssk.into_bytes(), x_ss.as_bytes(), &ek_arr, eph_pk.as_bytes());
    Ok((
        HybridKemCiphertext {
            ml_kem_ct_b64: URL_SAFE_NO_PAD.encode(ct.into_bytes()),
            x25519_epk_b64: URL_SAFE_NO_PAD.encode(eph_pk.as_bytes()),
        },
        combined,
    ))
}

pub fn hybrid_kem_decapsulate(
    sk: &HybridKemSecretKey,
    pk: &HybridKemPublicKey,
    ct: &HybridKemCiphertext,
) -> Result<MasterKey512, CryptoError> {
    let dk_raw = URL_SAFE_NO_PAD
        .decode(&sk.ml_kem_dk_b64)
        .map_err(|_| CryptoError::InvalidEncoding)?;
    let dk_arr: [u8; ml_kem_1024::DK_LEN] = dk_raw
        .try_into()
        .map_err(|_| CryptoError::InvalidKeyLength)?;
    let dk = ml_kem_1024::DecapsKey::try_from_bytes(dk_arr).map_err(|_| CryptoError::KemFailed)?;

    let ct_raw = URL_SAFE_NO_PAD
        .decode(&ct.ml_kem_ct_b64)
        .map_err(|_| CryptoError::InvalidEncoding)?;
    let ct_arr: [u8; ml_kem_1024::CT_LEN] = ct_raw
        .try_into()
        .map_err(|_| CryptoError::InvalidKeyLength)?;
    let kem_ct =
        ml_kem_1024::CipherText::try_from_bytes(ct_arr).map_err(|_| CryptoError::KemFailed)?;
    let ssk = dk.try_decaps(&kem_ct).map_err(|_| CryptoError::KemFailed)?;

    let xsk_raw = URL_SAFE_NO_PAD
        .decode(&sk.x25519_sk_b64)
        .map_err(|_| CryptoError::InvalidEncoding)?;
    let xsk_arr: [u8; 32] = xsk_raw
        .try_into()
        .map_err(|_| CryptoError::InvalidKeyLength)?;
    let x_sk = X25519Secret::from(xsk_arr);

    let epk_raw = URL_SAFE_NO_PAD
        .decode(&ct.x25519_epk_b64)
        .map_err(|_| CryptoError::InvalidEncoding)?;
    let epk_arr: [u8; 32] = epk_raw
        .try_into()
        .map_err(|_| CryptoError::InvalidKeyLength)?;
    let eph_pk = X25519Public::from(epk_arr);
    let x_ss = x_sk.diffie_hellman(&eph_pk);

    let ek_raw = URL_SAFE_NO_PAD
        .decode(&pk.ml_kem_ek_b64)
        .map_err(|_| CryptoError::InvalidEncoding)?;

    Ok(combine_kem_secrets(&ssk.into_bytes(), x_ss.as_bytes(), &ek_raw, &epk_arr))
}

fn combine_kem_secrets(
    ml_kem_ss: &[u8],
    x25519_ss: &[u8],
    ml_kem_ek: &[u8],
    x25519_epk: &[u8],
) -> MasterKey512 {
    let mut ikm = Zeroizing::new(Vec::with_capacity(ml_kem_ss.len() + x25519_ss.len()));
    ikm.extend_from_slice(ml_kem_ss);
    ikm.extend_from_slice(x25519_ss);

    let mut transcript = Vec::with_capacity(ml_kem_ek.len() + x25519_epk.len() + 16);
    transcript.extend_from_slice(b"bf4-kem-v1:");
    transcript.extend_from_slice(ml_kem_ek);
    transcript.extend_from_slice(x25519_epk);

    let hk = Hkdf::<Sha512>::new(Some(&transcript), &ikm);
    let mut out = [0u8; 64];
    hk.expand(b"bf4-hybrid-master-512", &mut out)
        .expect("64 bytes fits HKDF-SHA-512");
    MasterKey512(out)
}

// --- Hybrid Post-Quantum Signatures: ML-DSA-87 (FIPS 204) + Ed25519 ---

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct HybridVerifyingKey {
    pub algorithm: String,
    pub ml_dsa_pk_b64: String,
    pub ed25519_pk_b64: String,
}

impl HybridVerifyingKey {
    pub fn canonical_bytes(&self) -> Vec<u8> {
        let mut out = Vec::with_capacity(
            self.algorithm.len() + self.ml_dsa_pk_b64.len() + self.ed25519_pk_b64.len() + 4,
        );
        out.extend_from_slice(self.algorithm.as_bytes());
        out.push(b'|');
        out.extend_from_slice(self.ml_dsa_pk_b64.as_bytes());
        out.push(b'|');
        out.extend_from_slice(self.ed25519_pk_b64.as_bytes());
        out
    }

    pub fn verify(&self, message: &[u8], sig: &HybridSignature) -> Result<(), CryptoError> {
        let pk_raw = URL_SAFE_NO_PAD
            .decode(&self.ml_dsa_pk_b64)
            .map_err(|_| CryptoError::InvalidEncoding)?;
        let pk_arr: [u8; ml_dsa_87::PK_LEN] = pk_raw
            .try_into()
            .map_err(|_| CryptoError::InvalidKeyLength)?;
        let ml_pk =
            ml_dsa_87::PublicKey::try_from_bytes(pk_arr).map_err(|_| CryptoError::VerifyFailed)?;

        let sig_raw = URL_SAFE_NO_PAD
            .decode(&sig.ml_dsa_sig_b64)
            .map_err(|_| CryptoError::InvalidEncoding)?;
        let sig_arr: [u8; ml_dsa_87::SIG_LEN] = sig_raw
            .try_into()
            .map_err(|_| CryptoError::VerifyFailed)?;
        if !ml_pk.verify(message, &sig_arr, SIG_CONTEXT) {
            return Err(CryptoError::VerifyFailed);
        }

        let ed_pk_raw = URL_SAFE_NO_PAD
            .decode(&self.ed25519_pk_b64)
            .map_err(|_| CryptoError::InvalidEncoding)?;
        let ed_pk_arr: [u8; 32] = ed_pk_raw
            .try_into()
            .map_err(|_| CryptoError::InvalidKeyLength)?;
        let ed_pk = VerifyingKey::from_bytes(&ed_pk_arr).map_err(|_| CryptoError::VerifyFailed)?;

        let ed_sig_raw = URL_SAFE_NO_PAD
            .decode(&sig.ed25519_sig_b64)
            .map_err(|_| CryptoError::InvalidEncoding)?;
        let ed_sig_arr: [u8; 64] = ed_sig_raw
            .try_into()
            .map_err(|_| CryptoError::VerifyFailed)?;
        let ed_sig = EdSignature::from_bytes(&ed_sig_arr);

        let mut ed_msg = Vec::with_capacity(SIG_CONTEXT.len() + 1 + message.len());
        ed_msg.extend_from_slice(SIG_CONTEXT);
        ed_msg.push(0);
        ed_msg.extend_from_slice(message);

        ed_pk
            .verify(&ed_msg, &ed_sig)
            .map_err(|_| CryptoError::VerifyFailed)
    }
}

#[derive(Clone, Serialize, Deserialize, Zeroize, ZeroizeOnDrop)]
pub struct HybridSigningKey {
    pub algorithm: String,
    pub ml_dsa_sk_b64: String,
    pub ed25519_sk_b64: String,
    #[zeroize(skip)]
    pub public: HybridVerifyingKey,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct HybridSignature {
    pub ml_dsa_sig_b64: String,
    pub ed25519_sig_b64: String,
}

pub fn hybrid_sign_keygen() -> Result<HybridSigningKey, CryptoError> {
    let (pk, sk) = ml_dsa_87::try_keygen().map_err(|_| CryptoError::SignFailed)?;
    let ed_sk = SigningKey::generate(&mut OsRng);
    let ed_pk = ed_sk.verifying_key();

    let public = HybridVerifyingKey {
        algorithm: "ML-DSA-87+Ed25519".to_string(),
        ml_dsa_pk_b64: URL_SAFE_NO_PAD.encode(pk.into_bytes()),
        ed25519_pk_b64: URL_SAFE_NO_PAD.encode(ed_pk.to_bytes()),
    };
    Ok(HybridSigningKey {
        algorithm: "ML-DSA-87+Ed25519".to_string(),
        ml_dsa_sk_b64: URL_SAFE_NO_PAD.encode(sk.into_bytes()),
        ed25519_sk_b64: URL_SAFE_NO_PAD.encode(ed_sk.to_bytes()),
        public,
    })
}

impl HybridSigningKey {
    pub fn sign(&self, message: &[u8]) -> Result<HybridSignature, CryptoError> {
        let sk_raw = URL_SAFE_NO_PAD
            .decode(&self.ml_dsa_sk_b64)
            .map_err(|_| CryptoError::InvalidEncoding)?;
        let sk_arr: [u8; ml_dsa_87::SK_LEN] = sk_raw
            .try_into()
            .map_err(|_| CryptoError::InvalidKeyLength)?;
        let ml_sk =
            ml_dsa_87::PrivateKey::try_from_bytes(sk_arr).map_err(|_| CryptoError::SignFailed)?;
        let ml_sig = ml_sk
            .try_sign(message, SIG_CONTEXT)
            .map_err(|_| CryptoError::SignFailed)?;

        let ed_raw = URL_SAFE_NO_PAD
            .decode(&self.ed25519_sk_b64)
            .map_err(|_| CryptoError::InvalidEncoding)?;
        let ed_arr: [u8; 32] = ed_raw
            .try_into()
            .map_err(|_| CryptoError::InvalidKeyLength)?;
        let ed_sk = SigningKey::from_bytes(&ed_arr);

        let mut ed_msg = Vec::with_capacity(SIG_CONTEXT.len() + 1 + message.len());
        ed_msg.extend_from_slice(SIG_CONTEXT);
        ed_msg.push(0);
        ed_msg.extend_from_slice(message);
        let ed_sig = ed_sk.sign(&ed_msg);

        Ok(HybridSignature {
            ml_dsa_sig_b64: URL_SAFE_NO_PAD.encode(ml_sig),
            ed25519_sig_b64: URL_SAFE_NO_PAD.encode(ed_sig.to_bytes()),
        })
    }
}

/// Tamper-evident SHA-512 hash chain entry.
pub fn compute_audit_hash(
    prev_hash: &str,
    timestamp: i64,
    scope: &str,
    actor: &str,
    action: &str,
    payload_json: &str,
) -> String {
    let mut hasher = Sha512::new();
    hasher.update(prev_hash.as_bytes());
    hasher.update(b"|");
    hasher.update(timestamp.to_string().as_bytes());
    hasher.update(b"|");
    hasher.update(scope.as_bytes());
    hasher.update(b"|");
    hasher.update(actor.as_bytes());
    hasher.update(b"|");
    hasher.update(action.as_bytes());
    hasher.update(b"|");
    hasher.update(payload_json.as_bytes());
    hex::encode(hasher.finalize())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn pq_round_trips() {
        let (pk, sk) = hybrid_kem_keygen().unwrap();
        let (ct, ss1) = hybrid_kem_encapsulate(&pk).unwrap();
        let ss2 = hybrid_kem_decapsulate(&sk, &pk, &ct).unwrap();
        assert_eq!(ss1.as_bytes(), ss2.as_bytes());

        let sig_sk = hybrid_sign_keygen().unwrap();
        let sig = sig_sk.sign(b"beaconfix-v4-test").unwrap();
        sig_sk.public.verify(b"beaconfix-v4-test", &sig).unwrap();
        assert!(sig_sk.public.verify(b"beaconfix-v4-evil", &sig).is_err());

        let mk = MasterKey512::generate();
        let blob = cascade_encrypt(&mk, b"secret-fix-payload", b"aad:1").unwrap();
        let pt = cascade_decrypt(&mk, &blob, b"aad:1").unwrap();
        assert_eq!(pt.as_slice(), b"secret-fix-payload");
        assert!(cascade_decrypt(&mk, &blob, b"aad:2").is_err());
    }
}

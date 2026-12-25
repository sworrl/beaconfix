use base64::{engine::general_purpose::URL_SAFE_NO_PAD, Engine as _};
use chacha20poly1305::{
    aead::{Aead, KeyInit, Payload},
    ChaCha20Poly1305, Nonce,
};
use hkdf::Hkdf;
use hmac::{Hmac, Mac};
use rand::rngs::OsRng;
use rand::RngCore;
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256, Sha512};
use subtle::ConstantTimeEq;
use x25519_dalek::{PublicKey, StaticSecret};
use zeroize::Zeroizing;

use crate::CryptoError;

type HmacSha512 = Hmac<Sha512>;

pub const PREFIX: &str = "bfs3:";
pub const SEALED_TYPE: &str = "application/vnd.beaconfix.sealed";
pub const TIME_WINDOW_S: i64 = 300;
pub const H_DEVICE: &str = "x-bf-device";
pub const H_COUNTER: &str = "x-bf-counter";
pub const H_TIME: &str = "x-bf-time";
pub const H_NONCE: &str = "x-bf-nonce";
pub const H_SEALED: &str = "x-bf-seal";

pub fn b64u(b: &[u8]) -> String {
    URL_SAFE_NO_PAD.encode(b)
}

pub fn unb64u(s: &str) -> Result<Vec<u8>, CryptoError> {
    URL_SAFE_NO_PAD
        .decode(s.trim().trim_end_matches('='))
        .map_err(|_| CryptoError::InvalidEncoding)
}

pub fn random_bytes<const N: usize>() -> [u8; N] {
    let mut b = [0u8; N];
    OsRng.fill_bytes(&mut b);
    b
}

pub fn x25519_keygen() -> ([u8; 32], [u8; 32]) {
    let sk = StaticSecret::random_from_rng(OsRng);
    let pk = PublicKey::from(&sk);
    (sk.to_bytes(), pk.to_bytes())
}

pub fn x25519_public(sk_bytes: &[u8; 32]) -> [u8; 32] {
    let sk = StaticSecret::from(*sk_bytes);
    PublicKey::from(&sk).to_bytes()
}

pub fn x25519_shared(sk_bytes: &[u8; 32], pk_bytes: &[u8; 32]) -> Result<[u8; 32], CryptoError> {
    let sk = StaticSecret::from(*sk_bytes);
    let pk = PublicKey::from(*pk_bytes);
    let ss = sk.diffie_hellman(&pk).to_bytes();
    if ss.iter().all(|&x| x == 0) {
        return Err(CryptoError::KemFailed);
    }
    Ok(ss)
}

pub fn hkdf_sha512(ikm: &[u8], salt: &[u8], info: &[u8], len: usize) -> Vec<u8> {
    let salt_opt = if salt.is_empty() { None } else { Some(salt) };
    let hk = Hkdf::<Sha512>::new(salt_opt, ikm);
    let mut out = vec![0u8; len];
    hk.expand(info, &mut out).expect("valid hkdf length");
    out
}

pub fn hmac_sha512_hex(key: &[u8], msg: &[u8]) -> String {
    let mut mac = <HmacSha512 as Mac>::new_from_slice(key).expect("hmac key");
    mac.update(msg);
    hex::encode(mac.finalize().into_bytes())
}

pub fn ct_eq_str(a: &str, b: &str) -> bool {
    a.as_bytes().ct_eq(b.as_bytes()).into()
}

pub fn fingerprint(server_pub: &[u8]) -> String {
    hex::encode(Sha256::digest(server_pub))[..32].to_string()
}

pub fn device_id(device_pub: &[u8]) -> String {
    format!("d{}", &hex::encode(Sha256::digest(device_pub))[..24])
}

pub fn root_key(shared: &[u8], server_pub: &[u8], device_pub: &[u8]) -> Zeroizing<[u8; 32]> {
    let mut h = Sha256::new();
    h.update(b"bfs3");
    h.update(server_pub);
    h.update(device_pub);
    let salt = h.finalize();
    let v = hkdf_sha512(shared, &salt, b"beaconfix.bfs3.root", 32);
    let mut out = Zeroizing::new([0u8; 32]);
    out.copy_from_slice(&v);
    out
}

pub fn enroll_mac(
    invite_secret: &[u8],
    invite_id: &str,
    name: &str,
    kind: &str,
    pub_b64: &str,
    ts: i64,
) -> String {
    let msg = format!("bfs3-enroll\n{invite_id}\n{name}\n{kind}\n{pub_b64}\n{ts}");
    hmac_sha512_hex(invite_secret, msg.as_bytes())
}

pub fn enroll_proof(rk: &[u8; 32], dev_id: &str) -> String {
    let msg = format!("bfs3-enrolled\n{dev_id}");
    hmac_sha512_hex(rk, msg.as_bytes())
}

pub fn derive_msg_key(rk: &[u8; 32], label: &[u8], counter: u64, seq: Option<u64>) -> Zeroizing<[u8; 32]> {
    let mut info = Vec::with_capacity(label.len() + 16);
    info.extend_from_slice(label);
    info.extend_from_slice(&counter.to_be_bytes());
    if let Some(s) = seq {
        info.extend_from_slice(&s.to_be_bytes());
    }
    let v = hkdf_sha512(rk, b"", &info, 32);
    let mut out = Zeroizing::new([0u8; 32]);
    out.copy_from_slice(&v);
    out
}

pub fn seal_aead(key: &[u8; 32], nonce: &[u8; 12], aad: &[u8], plaintext: &[u8]) -> Result<Vec<u8>, CryptoError> {
    let c = ChaCha20Poly1305::new_from_slice(key).map_err(|_| CryptoError::InvalidKeyLength)?;
    c.encrypt(Nonce::from_slice(nonce), Payload { msg: plaintext, aad })
        .map_err(|_| CryptoError::EncryptFailed)
}

pub fn open_aead(key: &[u8; 32], nonce: &[u8; 12], aad: &[u8], sealed: &[u8]) -> Result<Vec<u8>, CryptoError> {
    if sealed.len() < 16 {
        return Err(CryptoError::DecryptFailed);
    }
    let c = ChaCha20Poly1305::new_from_slice(key).map_err(|_| CryptoError::InvalidKeyLength)?;
    c.decrypt(Nonce::from_slice(nonce), Payload { msg: sealed, aad })
        .map_err(|_| CryptoError::DecryptFailed)
}

#[allow(clippy::too_many_arguments)]
pub fn seal_request(
    rk: &[u8; 32],
    dev_id: &str,
    method: &str,
    target: &str,
    counter: u64,
    ts: i64,
    nonce: &[u8; 12],
    plaintext: &[u8],
) -> Result<Vec<u8>, CryptoError> {
    let key = derive_msg_key(rk, b"bfs3 req", counter, None);
    let aad = format!("bfs3\n{method}\n{target}\n{dev_id}\n{counter}\n{ts}");
    seal_aead(&key, nonce, aad.as_bytes(), plaintext)
}

#[allow(clippy::too_many_arguments)]
pub fn open_request(
    rk: &[u8; 32],
    dev_id: &str,
    method: &str,
    target: &str,
    counter: u64,
    ts: i64,
    nonce: &[u8; 12],
    sealed: &[u8],
) -> Result<Vec<u8>, CryptoError> {
    let key = derive_msg_key(rk, b"bfs3 req", counter, None);
    let aad = format!("bfs3\n{method}\n{target}\n{dev_id}\n{counter}\n{ts}");
    open_aead(&key, nonce, aad.as_bytes(), sealed)
}

pub fn seal_response(
    rk: &[u8; 32],
    dev_id: &str,
    counter: u64,
    status: u16,
    nonce: &[u8; 12],
    plaintext: &[u8],
) -> Result<Vec<u8>, CryptoError> {
    let key = derive_msg_key(rk, b"bfs3 resp", counter, None);
    let aad = format!("bfs3-resp\n{status}\n{dev_id}\n{counter}");
    seal_aead(&key, nonce, aad.as_bytes(), plaintext)
}

pub fn open_response(
    rk: &[u8; 32],
    dev_id: &str,
    counter: u64,
    status: u16,
    nonce: &[u8; 12],
    sealed: &[u8],
) -> Result<Vec<u8>, CryptoError> {
    let key = derive_msg_key(rk, b"bfs3 resp", counter, None);
    let aad = format!("bfs3-resp\n{status}\n{dev_id}\n{counter}");
    open_aead(&key, nonce, aad.as_bytes(), sealed)
}

pub fn seal_event(
    rk: &[u8; 32],
    dev_id: &str,
    counter: u64,
    seq: u64,
    nonce: &[u8; 12],
    json_bytes: &[u8],
) -> Result<String, CryptoError> {
    let key = derive_msg_key(rk, b"bfs3 evt", counter, Some(seq));
    let aad = format!("bfs3-evt\n{dev_id}\n{counter}\n{seq}");
    let ct = seal_aead(&key, nonce, aad.as_bytes(), json_bytes)?;
    let mut out = Vec::with_capacity(12 + ct.len());
    out.extend_from_slice(nonce);
    out.extend_from_slice(&ct);
    Ok(b64u(&out))
}

pub fn open_event(
    rk: &[u8; 32],
    dev_id: &str,
    counter: u64,
    seq: u64,
    line_b64: &str,
) -> Result<Vec<u8>, CryptoError> {
    let raw = unb64u(line_b64)?;
    if raw.len() < 12 + 16 {
        return Err(CryptoError::DecryptFailed);
    }
    let nonce: [u8; 12] = raw[..12].try_into().map_err(|_| CryptoError::InvalidKeyLength)?;
    let key = derive_msg_key(rk, b"bfs3 evt", counter, Some(seq));
    let aad = format!("bfs3-evt\n{dev_id}\n{counter}\n{seq}");
    open_aead(&key, &nonce, aad.as_bytes(), &raw[12..])
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct Invite {
    pub u: String,
    pub s: String,
    pub i: String,
    pub k: String,
    pub e: i64,
}

impl Invite {
    pub fn encode(&self) -> Result<String, CryptoError> {
        let json = serde_json::to_vec(self).map_err(|e| CryptoError::Protocol(e.to_string()))?;
        Ok(format!("{PREFIX}{}", b64u(&json)))
    }

    pub fn parse(raw: &str) -> Result<Self, CryptoError> {
        let trimmed = raw.trim();
        let body = trimmed
            .strip_prefix(PREFIX)
            .ok_or_else(|| CryptoError::Protocol("missing bfs3: prefix".into()))?;
        let bytes = unb64u(body)?;
        serde_json::from_slice(&bytes).map_err(|e| CryptoError::Protocol(e.to_string()))
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::Value;

    #[test]
    fn matches_bfs3_golden_vectors_byte_for_byte() {
        let path = concat!(env!("CARGO_MANIFEST_DIR"), "/../../../tests/fixtures/bfs3_vectors.json");
        let text = std::fs::read_to_string(path).expect("read bfs3_vectors.json");
        let v: Value = serde_json::from_str(&text).expect("parse vectors");

        let server_sk: [u8; 32] = unb64u(v["server_sk"].as_str().unwrap()).unwrap().try_into().unwrap();
        let server_pk: [u8; 32] = unb64u(v["server_pk"].as_str().unwrap()).unwrap().try_into().unwrap();
        let device_sk: [u8; 32] = unb64u(v["device_sk"].as_str().unwrap()).unwrap().try_into().unwrap();
        let device_pk: [u8; 32] = unb64u(v["device_pk"].as_str().unwrap()).unwrap().try_into().unwrap();

        assert_eq!(x25519_public(&server_sk), server_pk);
        assert_eq!(x25519_public(&device_sk), device_pk);
        assert_eq!(fingerprint(&server_pk), v["fingerprint"].as_str().unwrap());
        let dev_id = device_id(&device_pk);
        assert_eq!(dev_id, v["device_id"].as_str().unwrap());

        let shared = x25519_shared(&device_sk, &server_pk).unwrap();
        assert_eq!(b64u(&shared), v["shared"].as_str().unwrap());
        let rk = root_key(&shared, &server_pk, &device_pk);
        assert_eq!(b64u(rk.as_ref()), v["root_key"].as_str().unwrap());

        let en = &v["enroll"];
        let inv_secret = unb64u(en["invite_secret"].as_str().unwrap()).unwrap();
        let mac = enroll_mac(
            &inv_secret,
            en["invite_id"].as_str().unwrap(),
            en["name"].as_str().unwrap(),
            en["kind"].as_str().unwrap(),
            &b64u(&device_pk),
            en["ts"].as_i64().unwrap(),
        );
        assert_eq!(mac, en["mac"].as_str().unwrap());
        assert_eq!(enroll_proof(&rk, &dev_id), en["proof"].as_str().unwrap());

        for req in v["requests"].as_array().unwrap() {
            let counter = req["counter"].as_u64().unwrap();
            let method = req["method"].as_str().unwrap();
            let target = req["target"].as_str().unwrap();
            let ts = req["ts"].as_i64().unwrap();
            let nonce: [u8; 12] = unb64u(req["nonce"].as_str().unwrap()).unwrap().try_into().unwrap();
            let pt = req["plaintext"].as_str().unwrap().as_bytes();
            let key = derive_msg_key(&rk, b"bfs3 req", counter, None);
            assert_eq!(b64u(key.as_ref()), req["key"].as_str().unwrap());
            let sealed = seal_request(&rk, &dev_id, method, target, counter, ts, &nonce, pt).unwrap();
            assert_eq!(b64u(&sealed), req["sealed"].as_str().unwrap());
            let opened = open_request(&rk, &dev_id, method, target, counter, ts, &nonce, &sealed).unwrap();
            assert_eq!(opened, pt);
        }

        for resp in v["responses"].as_array().unwrap() {
            let counter = resp["counter"].as_u64().unwrap();
            let status = resp["status"].as_u64().unwrap() as u16;
            let nonce: [u8; 12] = unb64u(resp["nonce"].as_str().unwrap()).unwrap().try_into().unwrap();
            let pt = resp["plaintext"].as_str().unwrap().as_bytes();
            let sealed = seal_response(&rk, &dev_id, counter, status, &nonce, pt).unwrap();
            assert_eq!(b64u(&sealed), resp["sealed"].as_str().unwrap());
            let opened = open_response(&rk, &dev_id, counter, status, &nonce, &sealed).unwrap();
            assert_eq!(opened, pt);
        }

        for evt in v["events"].as_array().unwrap() {
            let counter = evt["counter"].as_u64().unwrap();
            let seq = evt["seq"].as_u64().unwrap();
            let nonce: [u8; 12] = unb64u(evt["nonce"].as_str().unwrap()).unwrap().try_into().unwrap();
            let pt = evt["plaintext"].as_str().unwrap().as_bytes();
            let line = seal_event(&rk, &dev_id, counter, seq, &nonce, pt).unwrap();
            assert_eq!(line, evt["line"].as_str().unwrap());
            let opened = open_event(&rk, &dev_id, counter, seq, &line).unwrap();
            assert_eq!(opened, pt);
        }
    }
}

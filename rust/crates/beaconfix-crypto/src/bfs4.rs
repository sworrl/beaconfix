use base64::{engine::general_purpose::URL_SAFE_NO_PAD, Engine as _};
use hkdf::Hkdf;
use hmac::{Hmac, Mac};
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256, Sha512};
use subtle::ConstantTimeEq;

use crate::pq::{
    cascade_decrypt, cascade_encrypt, hybrid_kem_decapsulate, hybrid_kem_encapsulate,
    hybrid_sign_keygen, HybridKemCiphertext, HybridKemPublicKey, HybridKemSecretKey,
    HybridSignature, HybridSigningKey, HybridVerifyingKey, MasterKey512,
};
use crate::CryptoError;

type HmacSha512 = Hmac<Sha512>;

pub const PREFIX: &str = "bfs4:";
pub const SEALED_TYPE: &str = "application/vnd.beaconfix.bfs4";
pub const TIME_WINDOW_S: i64 = 300;
pub const H_DEVICE: &str = "x-bf4-device";
pub const H_COUNTER: &str = "x-bf4-counter";
pub const H_TIME: &str = "x-bf4-time";
pub const H_SEALED: &str = "x-bf4-seal";
pub const H_SERVER_TIME: &str = "x-bf-time";

pub fn server_fingerprint(s_kem: &HybridKemPublicKey, s_sig: &HybridVerifyingKey) -> String {
    let mut h = Sha512::new();
    h.update(b"bf4-srv-fp:");
    h.update(s_kem.canonical_bytes());
    h.update(b":");
    h.update(s_sig.canonical_bytes());
    hex::encode(h.finalize())[..32].to_string()
}

pub fn device_id(dev_sig_pk: &HybridVerifyingKey) -> String {
    let hash = Sha256::digest(dev_sig_pk.canonical_bytes());
    format!("d4{}", &hex::encode(hash)[..24])
}

fn sha256_hex(bytes: &[u8]) -> String {
    hex::encode(Sha256::digest(bytes))
}

pub fn hmac_sha512_hex(key: &[u8], msg: &[u8]) -> String {
    let mut mac = <HmacSha512 as Mac>::new_from_slice(key).expect("hmac key");
    mac.update(msg);
    hex::encode(mac.finalize().into_bytes())
}

pub fn ct_eq_hex(a: &str, b: &str) -> bool {
    a.to_ascii_lowercase()
        .as_bytes()
        .ct_eq(b.to_ascii_lowercase().as_bytes())
        .into()
}

pub fn enroll_transcript(
    invite_id: &str,
    name: &str,
    kind: &str,
    dev_sig_pk: &HybridVerifyingKey,
    kem_ct: &HybridKemCiphertext,
    ts: i64,
) -> String {
    let sig_hash = sha256_hex(&dev_sig_pk.canonical_bytes());
    let ct_hash = sha256_hex(&kem_ct.canonical_bytes());
    format!("bfs4-enroll\n{invite_id}\n{name}\n{kind}\n{sig_hash}\n{ct_hash}\n{ts}")
}

pub fn enroll_proof(rk: &MasterKey512, dev_id: &str) -> String {
    let msg = format!("bfs4-enrolled\n{dev_id}");
    hmac_sha512_hex(rk.as_bytes(), msg.as_bytes())
}

pub fn server_proof_message(dev_id: &str, proof: &str) -> Vec<u8> {
    format!("bfs4-enrolled\n{dev_id}\n{proof}").into_bytes()
}

pub fn derive_msg_key(rk: &MasterKey512, label: &[u8], counter: u64, seq: Option<u64>) -> MasterKey512 {
    let hk = Hkdf::<Sha512>::new(None, rk.as_bytes());
    let mut info = Vec::with_capacity(label.len() + 16);
    info.extend_from_slice(label);
    info.extend_from_slice(&counter.to_be_bytes());
    if let Some(s) = seq {
        info.extend_from_slice(&s.to_be_bytes());
    }
    let mut out = [0u8; 64];
    hk.expand(&info, &mut out).expect("64 bytes fits HKDF-SHA-512");
    MasterKey512::from_bytes(out)
}

pub fn seal_request(
    rk: &MasterKey512,
    dev_id: &str,
    method: &str,
    target: &str,
    counter: u64,
    ts: i64,
    plaintext: &[u8],
) -> Result<Vec<u8>, CryptoError> {
    let mk = derive_msg_key(rk, b"bfs4 req", counter, None);
    let aad = format!("bfs4\n{method}\n{target}\n{dev_id}\n{counter}\n{ts}");
    cascade_encrypt(&mk, plaintext, aad.as_bytes())
}

pub fn open_request(
    rk: &MasterKey512,
    dev_id: &str,
    method: &str,
    target: &str,
    counter: u64,
    ts: i64,
    sealed: &[u8],
) -> Result<Vec<u8>, CryptoError> {
    let mk = derive_msg_key(rk, b"bfs4 req", counter, None);
    let aad = format!("bfs4\n{method}\n{target}\n{dev_id}\n{counter}\n{ts}");
    Ok(cascade_decrypt(&mk, sealed, aad.as_bytes())?.to_vec())
}

pub fn seal_response(
    rk: &MasterKey512,
    dev_id: &str,
    counter: u64,
    status: u16,
    plaintext: &[u8],
) -> Result<Vec<u8>, CryptoError> {
    let mk = derive_msg_key(rk, b"bfs4 resp", counter, None);
    let aad = format!("bfs4-resp\n{status}\n{dev_id}\n{counter}");
    cascade_encrypt(&mk, plaintext, aad.as_bytes())
}

pub fn open_response(
    rk: &MasterKey512,
    dev_id: &str,
    counter: u64,
    status: u16,
    sealed: &[u8],
) -> Result<Vec<u8>, CryptoError> {
    let mk = derive_msg_key(rk, b"bfs4 resp", counter, None);
    let aad = format!("bfs4-resp\n{status}\n{dev_id}\n{counter}");
    Ok(cascade_decrypt(&mk, sealed, aad.as_bytes())?.to_vec())
}

pub fn seal_event(
    rk: &MasterKey512,
    dev_id: &str,
    counter: u64,
    seq: u64,
    json_bytes: &[u8],
) -> Result<String, CryptoError> {
    let mk = derive_msg_key(rk, b"bfs4 evt", counter, Some(seq));
    let aad = format!("bfs4-evt\n{dev_id}\n{counter}\n{seq}");
    let sealed = cascade_encrypt(&mk, json_bytes, aad.as_bytes())?;
    Ok(URL_SAFE_NO_PAD.encode(sealed))
}

pub fn open_event(
    rk: &MasterKey512,
    dev_id: &str,
    counter: u64,
    seq: u64,
    line_b64: &str,
) -> Result<Vec<u8>, CryptoError> {
    let sealed = URL_SAFE_NO_PAD
        .decode(line_b64.trim().trim_end_matches('='))
        .map_err(|_| CryptoError::InvalidEncoding)?;
    let mk = derive_msg_key(rk, b"bfs4 evt", counter, Some(seq));
    let aad = format!("bfs4-evt\n{dev_id}\n{counter}\n{seq}");
    Ok(cascade_decrypt(&mk, &sealed, aad.as_bytes())?.to_vec())
}

/// Public-internet VPN-less BFS4 invite (`bfs4:<b64u JSON>`).
#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct InviteV4 {
    pub v: u8,
    pub u: String,
    pub s_kem: HybridKemPublicKey,
    pub s_sig: HybridVerifyingKey,
    pub i: String,
    pub k: String,
    pub e: i64,
}

impl InviteV4 {
    pub fn fingerprint(&self) -> String {
        server_fingerprint(&self.s_kem, &self.s_sig)
    }

    pub fn encode(&self) -> Result<String, CryptoError> {
        let json = serde_json::to_vec(self).map_err(|e| CryptoError::Protocol(e.to_string()))?;
        Ok(format!("{PREFIX}{}", URL_SAFE_NO_PAD.encode(json)))
    }

    pub fn parse(raw: &str) -> Result<Self, CryptoError> {
        let trimmed = raw.trim();
        let body = trimmed
            .strip_prefix(PREFIX)
            .ok_or_else(|| CryptoError::Protocol("missing bfs4: prefix".into()))?;
        let bytes = URL_SAFE_NO_PAD
            .decode(body.trim_end_matches('='))
            .map_err(|_| CryptoError::InvalidEncoding)?;
        let inv: Self = serde_json::from_slice(&bytes)
            .map_err(|e| CryptoError::Protocol(format!("invalid bfs4 invite JSON: {e}")))?;
        if inv.v != 4 {
            return Err(CryptoError::Protocol(format!("unsupported bfs4 invite version {}", inv.v)));
        }
        Ok(inv)
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct EnrollRequestV4 {
    pub invite_id: String,
    pub name: String,
    pub kind: String,
    pub ts: i64,
    pub kem_ct: HybridKemCiphertext,
    pub device_sig_pk: HybridVerifyingKey,
    pub mac: String,
    pub device_sig: HybridSignature,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct EnrollResponseV4 {
    pub device_id: String,
    pub fingerprint: String,
    pub proof: String,
    pub server_sig: HybridSignature,
    pub protocol: String,
}

#[derive(Clone, Serialize, Deserialize)]
pub struct ClientEnrollState {
    pub url: String,
    pub name: String,
    pub device_id: String,
    pub fingerprint: String,
    pub root_key_b64: String,
    pub device_sig_sk: HybridSigningKey,
    pub server_sig_pk: HybridVerifyingKey,
    pub request: EnrollRequestV4,
}

pub fn client_enroll_init(
    invite: &InviteV4,
    name: &str,
    kind: &str,
    ts: i64,
) -> Result<ClientEnrollState, CryptoError> {
    let invite_secret = URL_SAFE_NO_PAD
        .decode(invite.k.trim().trim_end_matches('='))
        .map_err(|_| CryptoError::InvalidEncoding)?;
    let (kem_ct, rk) = hybrid_kem_encapsulate(&invite.s_kem)?;
    let dev_sig_sk = hybrid_sign_keygen()?;
    let dev_id = device_id(&dev_sig_sk.public);
    let transcript = enroll_transcript(&invite.i, name, kind, &dev_sig_sk.public, &kem_ct, ts);
    let mac = hmac_sha512_hex(&invite_secret, transcript.as_bytes());
    let device_sig = dev_sig_sk.sign(transcript.as_bytes())?;

    let req = EnrollRequestV4 {
        invite_id: invite.i.clone(),
        name: name.to_string(),
        kind: kind.to_string(),
        ts,
        kem_ct,
        device_sig_pk: dev_sig_sk.public.clone(),
        mac,
        device_sig,
    };

    Ok(ClientEnrollState {
        url: invite.u.clone(),
        name: name.to_string(),
        device_id: dev_id,
        fingerprint: invite.fingerprint(),
        root_key_b64: rk.to_b64u().to_string(),
        device_sig_sk: dev_sig_sk,
        server_sig_pk: invite.s_sig.clone(),
        request: req,
    })
}

pub fn client_enroll_verify(
    state: &ClientEnrollState,
    resp: &EnrollResponseV4,
) -> Result<(), CryptoError> {
    if resp.device_id != state.device_id {
        return Err(CryptoError::Protocol("hub returned mismatched device_id".into()));
    }
    if !ct_eq_hex(&resp.fingerprint, &state.fingerprint) {
        return Err(CryptoError::Protocol("hub fingerprint mismatch".into()));
    }
    let rk = MasterKey512::from_b64u(&state.root_key_b64)?;
    let expected_proof = enroll_proof(&rk, &state.device_id);
    if !ct_eq_hex(&resp.proof, &expected_proof) {
        return Err(CryptoError::VerifyFailed);
    }
    let msg = server_proof_message(&state.device_id, &resp.proof);
    state.server_sig_pk.verify(&msg, &resp.server_sig)
}

pub fn server_enroll_verify_and_derive(
    server_kem_pk: &HybridKemPublicKey,
    server_kem_sk: &HybridKemSecretKey,
    server_sig_sk: &HybridSigningKey,
    invite_secret: &[u8],
    req: &EnrollRequestV4,
    now_s: i64,
) -> Result<(String, MasterKey512, EnrollResponseV4), CryptoError> {
    if (now_s - req.ts).abs() > TIME_WINDOW_S {
        return Err(CryptoError::Protocol("timestamp outside window".into()));
    }
    let transcript = enroll_transcript(
        &req.invite_id,
        &req.name,
        &req.kind,
        &req.device_sig_pk,
        &req.kem_ct,
        req.ts,
    );
    let expected_mac = hmac_sha512_hex(invite_secret, transcript.as_bytes());
    if !ct_eq_hex(&req.mac, &expected_mac) {
        return Err(CryptoError::VerifyFailed);
    }
    req.device_sig_pk.verify(transcript.as_bytes(), &req.device_sig)?;

    let rk = hybrid_kem_decapsulate(server_kem_sk, server_kem_pk, &req.kem_ct)?;
    let dev_id = device_id(&req.device_sig_pk);
    let fp = server_fingerprint(server_kem_pk, &server_sig_sk.public);
    let proof = enroll_proof(&rk, &dev_id);
    let proof_msg = server_proof_message(&dev_id, &proof);
    let server_sig = server_sig_sk.sign(&proof_msg)?;

    Ok((
        dev_id.clone(),
        rk,
        EnrollResponseV4 {
            device_id: dev_id,
            fingerprint: fp,
            proof,
            server_sig,
            protocol: "bfs4".to_string(),
        },
    ))
}

/// 128-bit sliding replay window for out-of-order concurrent requests.
#[derive(Debug, Clone, Default, Serialize, Deserialize)]
pub struct ReplayWindow {
    pub highest: u64,
    pub bitmap: u128,
}

impl ReplayWindow {
    pub fn accept(&mut self, counter: u64) -> bool {
        if counter == 0 {
            return false;
        }
        if self.highest == 0 {
            self.highest = counter;
            self.bitmap = 1;
            return true;
        }
        if counter > self.highest {
            let shift = counter - self.highest;
            if shift >= 128 {
                self.bitmap = 1;
            } else {
                self.bitmap = (self.bitmap << shift) | 1;
            }
            self.highest = counter;
            true
        } else {
            let delta = self.highest - counter;
            if delta >= 128 {
                return false;
            }
            let mask = 1u128 << delta;
            if (self.bitmap & mask) != 0 {
                return false;
            }
            self.bitmap |= mask;
            true
        }
    }

    pub fn save_str(&self) -> String {
        format!("{}:{:032x}", self.highest, self.bitmap)
    }

    pub fn load_str(s: &str) -> Self {
        let Some((h, b)) = s.trim().split_once(':') else {
            return Self::default();
        };
        let highest = h.parse::<u64>().unwrap_or(0);
        let bitmap = u128::from_str_radix(b, 16).unwrap_or(0);
        Self { highest, bitmap }
    }

    pub fn merge(&mut self, other: &ReplayWindow) {
        if other.highest > self.highest {
            *self = other.clone();
        } else if other.highest == self.highest {
            self.bitmap |= other.bitmap;
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::pq::hybrid_kem_keygen;

    #[test]
    fn bfs4_enroll_seal_event_and_replay_window() {
        let (s_kem_pk, s_kem_sk) = hybrid_kem_keygen().unwrap();
        let s_sig_sk = hybrid_sign_keygen().unwrap();
        let inv_secret = [0x5Au8; 32];
        let inv = InviteV4 {
            v: 4,
            u: "https://hub.example.org/".to_string(),
            s_kem: s_kem_pk.clone(),
            s_sig: s_sig_sk.public.clone(),
            i: "0011223344556677".to_string(),
            k: URL_SAFE_NO_PAD.encode(inv_secret),
            e: 1_900_000_000,
        };
        let encoded = inv.encode().unwrap();
        let parsed = InviteV4::parse(&encoded).unwrap();
        assert_eq!(parsed.fingerprint(), inv.fingerprint());

        let state = client_enroll_init(&parsed, "Pixel 10", "android", 1_800_000_000).unwrap();
        let (dev_id, srv_rk, resp) = server_enroll_verify_and_derive(
            &s_kem_pk,
            &s_kem_sk,
            &s_sig_sk,
            &inv_secret,
            &state.request,
            1_800_000_010,
        )
        .unwrap();
        client_enroll_verify(&state, &resp).unwrap();

        let cli_rk = MasterKey512::from_b64u(&state.root_key_b64).unwrap();
        assert_eq!(cli_rk.as_bytes(), srv_rk.as_bytes());

        let payload = br#"{"device":"Pixel","observations":[]}"#;
        let sealed_req =
            seal_request(&cli_rk, &dev_id, "POST", "/api/v4/db/sync", 1, 1_800_000_012, payload)
                .unwrap();
        let opened_req =
            open_request(&srv_rk, &dev_id, "POST", "/api/v4/db/sync", 1, 1_800_000_012, &sealed_req)
                .unwrap();
        assert_eq!(opened_req, payload);
        assert!(
            open_request(&srv_rk, &dev_id, "GET", "/api/v4/db/sync", 1, 1_800_000_012, &sealed_req)
                .is_err()
        );

        let sealed_resp = seal_response(&srv_rk, &dev_id, 1, 200, br#"{"ok":true}"#).unwrap();
        let opened_resp = open_response(&cli_rk, &dev_id, 1, 200, &sealed_resp).unwrap();
        assert_eq!(opened_resp, br#"{"ok":true}"#);

        let evt = seal_event(&srv_rk, &dev_id, 5, 1, br#"{"type":"fix","seq":1}"#).unwrap();
        let opened_evt = open_event(&cli_rk, &dev_id, 5, 1, &evt).unwrap();
        assert_eq!(opened_evt, br#"{"type":"fix","seq":1}"#);

        let mut win = ReplayWindow::default();
        assert!(win.accept(1));
        assert!(!win.accept(1));
        assert!(win.accept(5));
        assert!(win.accept(3));
        assert!(!win.accept(3));
        assert!(win.accept(200));
        assert!(!win.accept(5)); // outside 128 window
        let rt = ReplayWindow::load_str(&win.save_str());
        assert_eq!(rt.highest, 200);
        assert_eq!(rt.bitmap, win.bitmap);
    }
}

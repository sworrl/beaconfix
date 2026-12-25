//! ScutePack(TM) v3 (`bfsp3:`) double-AEAD vault container for BeaconFix records.
//! Adapted from Falcon Technix ScutePack v3 (WanderMage / FamilyGator).

use std::io::{Read, Write};

use base64::{engine::general_purpose::URL_SAFE_NO_PAD, Engine as _};
use chacha20poly1305::{
    aead::{Aead, KeyInit, Payload},
    XChaCha20Poly1305, XNonce,
};
use flate2::{read::DeflateDecoder, write::DeflateEncoder, Compression};
use hkdf::Hkdf;
use hmac::{Hmac, Mac};
use rand::rngs::StdRng;
use rand::{Rng, RngCore, SeedableRng};
use serde::{Deserialize, Serialize};
use serde_json::{Map, Value};
use sha2::{Digest, Sha256};
use zeroize::Zeroizing;

use crate::CryptoError;

type HmacSha256 = Hmac<Sha256>;

pub const PREFIX: &str = "bfsp3:";
pub const CURRENT_EPOCH: u8 = 3;

const FRAME_MAGIC: [u8; 4] = [0x42, 0x46, 0x53, 0x50]; // "BFSP"
const FRAME_VER: u8 = 3;
const FRAME_FLAGS: u8 = 0x07;
const OUTER_PREFIX_LEN: usize = 52;
const NONCE_LEN: usize = 24;
const SALT_LEN: usize = 24;
const TAG_LEN: usize = 32;
const INNER_HEADER_LEN: usize = 14;
const CHUNK_CHAFF: u8 = 0x00;
const CHUNK_CUSTOM: u8 = 0xFE;
const CHUNK_SCALAR: u8 = 0xFF;
const MAX_TLV_CHUNKS: usize = 256;
const MAX_DEFLATE_BYTES: usize = 262_144;
const BUCKET_SIZES: &[usize] = &[1024, 4096, 16384, 32768, 65536];

const FIELD_OPCODES: &[(u8, &str)] = &[
    (0x10, "device_id"),
    (0x11, "name"),
    (0x12, "kind"),
    (0x13, "protocol"),
    (0x14, "url"),
    (0x15, "fingerprint"),
    (0x16, "bssid"),
    (0x17, "ssid"),
    (0x18, "lat"),
    (0x19, "lon"),
    (0x1A, "acc"),
    (0x1B, "source"),
    (0x1C, "time"),
    (0x1D, "secret"),
    (0x1E, "root_key"),
    (0x1F, "notes"),
];

struct Subkeys {
    outer: Zeroizing<[u8; 32]>,
    inner: Zeroizing<[u8; 32]>,
    obf: Zeroizing<[u8; 32]>,
    perm: Zeroizing<[u8; 32]>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct PackContext {
    pub scope: String,
    pub domain: String,
    pub record_id: String,
    pub rev: u64,
    #[serde(default = "default_epoch")]
    pub key_epoch: u8,
}

fn default_epoch() -> u8 {
    CURRENT_EPOCH
}

impl PackContext {
    pub fn binding(&self) -> String {
        format!(
            "bfsp3:{}:{}:{}:{}:{}",
            self.scope, self.domain, self.record_id, self.rev, self.key_epoch
        )
    }
}

fn expand_32(hk: &Hkdf<Sha256>, info: &str) -> Result<Zeroizing<[u8; 32]>, CryptoError> {
    let mut out = Zeroizing::new([0u8; 32]);
    hk.expand(info.as_bytes(), out.as_mut())
        .map_err(|_| CryptoError::KdfFailed)?;
    Ok(out)
}

fn derive_subkeys(master: &[u8; 32], binding: &str, salt: &[u8; SALT_LEN]) -> Result<Subkeys, CryptoError> {
    let hk = Hkdf::<Sha256>::new(Some(salt), master);
    Ok(Subkeys {
        outer: expand_32(&hk, &format!("{binding}:outer"))?,
        inner: expand_32(&hk, &format!("{binding}:inner"))?,
        obf: expand_32(&hk, &format!("{binding}:obf"))?,
        perm: expand_32(&hk, &format!("{binding}:perm"))?,
    })
}

fn choose_bucket(needed: usize) -> Result<usize, CryptoError> {
    for &b in BUCKET_SIZES {
        if needed <= b {
            return Ok(b);
        }
    }
    Err(CryptoError::Protocol("record exceeds 64 KiB bfsp3 bucket".into()))
}

fn encode_tlv(value: &Value, obf: &[u8; 32], perm: &[u8; 32]) -> Result<Zeroizing<Vec<u8>>, CryptoError> {
    let mut chunks: Vec<Vec<u8>> = Vec::new();
    match value {
        Value::Object(map) => {
            if map.len() > MAX_TLV_CHUNKS - 4 {
                return Err(CryptoError::Protocol("too many fields".into()));
            }
            for (k, v) in map {
                let mut val_bytes =
                    serde_json::to_vec(v).map_err(|e| CryptoError::Protocol(e.to_string()))?;
                if let Some((op, _)) = FIELD_OPCODES.iter().find(|(_, lbl)| *lbl == k) {
                    let mut entry = Vec::with_capacity(5 + val_bytes.len());
                    entry.push(*op);
                    entry.extend_from_slice(&(val_bytes.len() as u32).to_be_bytes());
                    entry.append(&mut val_bytes);
                    chunks.push(entry);
                } else {
                    let kb = k.as_bytes();
                    let mut entry = Vec::with_capacity(7 + kb.len() + val_bytes.len());
                    entry.push(CHUNK_CUSTOM);
                    entry.extend_from_slice(&(val_bytes.len() as u32).to_be_bytes());
                    entry.extend_from_slice(&(kb.len() as u16).to_be_bytes());
                    entry.extend_from_slice(kb);
                    entry.append(&mut val_bytes);
                    chunks.push(entry);
                }
            }
        }
        other => {
            let mut raw =
                serde_json::to_vec(other).map_err(|e| CryptoError::Protocol(e.to_string()))?;
            let mut entry = Vec::with_capacity(5 + raw.len());
            entry.push(CHUNK_SCALAR);
            entry.extend_from_slice(&(raw.len() as u32).to_be_bytes());
            entry.append(&mut raw);
            chunks.push(entry);
        }
    }

    let mut rng = rand::thread_rng();
    for _ in 0..rng.gen_range(2usize..=4usize) {
        if chunks.len() >= MAX_TLV_CHUNKS {
            break;
        }
        let mut chaff = vec![0u8; rng.gen_range(8usize..=32usize)];
        rng.fill_bytes(&mut chaff);
        let mut entry = Vec::with_capacity(5 + chaff.len());
        entry.push(CHUNK_CHAFF);
        entry.extend_from_slice(&(chaff.len() as u32).to_be_bytes());
        entry.append(&mut chaff);
        chunks.push(entry);
    }

    let mut prng = StdRng::from_seed(*perm);
    for i in (1..chunks.len()).rev() {
        let j = prng.gen_range(0..=i);
        chunks.swap(i, j);
    }

    let mut out = Zeroizing::new(Vec::new());
    for (idx, chunk) in chunks.into_iter().enumerate() {
        if let Some((first, rest)) = chunk.split_first() {
            out.push(*first ^ obf[idx % 32]);
            out.extend_from_slice(rest);
        }
    }
    Ok(out)
}

fn decode_tlv(raw: &[u8], obf: &[u8; 32]) -> Result<Value, CryptoError> {
    let mut cur = 0usize;
    let mut map = Map::new();
    let mut scalar: Option<Value> = None;

    for idx in 0..MAX_TLV_CHUNKS {
        if cur >= raw.len() {
            break;
        }
        let op = raw[cur] ^ obf[idx % 32];
        cur += 1;
        if cur + 4 > raw.len() {
            return Err(CryptoError::DecryptFailed);
        }
        let val_len = u32::from_be_bytes(raw[cur..cur + 4].try_into().unwrap()) as usize;
        cur += 4;
        if op == CHUNK_CUSTOM {
            if cur + 2 > raw.len() {
                return Err(CryptoError::DecryptFailed);
            }
            let klen = u16::from_be_bytes(raw[cur..cur + 2].try_into().unwrap()) as usize;
            cur += 2;
            if cur + klen + val_len > raw.len() {
                return Err(CryptoError::DecryptFailed);
            }
            let key = std::str::from_utf8(&raw[cur..cur + klen])
                .map_err(|_| CryptoError::DecryptFailed)?;
            cur += klen;
            let parsed: Value =
                serde_json::from_slice(&raw[cur..cur + val_len]).map_err(|_| CryptoError::DecryptFailed)?;
            cur += val_len;
            map.insert(key.to_string(), parsed);
        } else {
            if cur + val_len > raw.len() {
                return Err(CryptoError::DecryptFailed);
            }
            let slice = &raw[cur..cur + val_len];
            cur += val_len;
            if op == CHUNK_CHAFF {
                continue;
            }
            let parsed: Value =
                serde_json::from_slice(slice).map_err(|_| CryptoError::DecryptFailed)?;
            if op == CHUNK_SCALAR {
                scalar = Some(parsed);
            } else if let Some((_, lbl)) = FIELD_OPCODES.iter().find(|(c, _)| *c == op) {
                map.insert((*lbl).to_string(), parsed);
            }
        }
    }
    Ok(scalar.unwrap_or(Value::Object(map)))
}

pub fn pack_v3(master_key: &[u8; 32], ctx: &PackContext, value: &Value) -> Result<String, CryptoError> {
    let mut salt = [0u8; SALT_LEN];
    let mut outer_nonce = [0u8; NONCE_LEN];
    let mut inner_nonce = [0u8; NONCE_LEN];
    let mut rng = rand::thread_rng();
    rng.fill_bytes(&mut salt);
    rng.fill_bytes(&mut outer_nonce);
    rng.fill_bytes(&mut inner_nonce);

    let binding = ctx.binding();
    let sk = derive_subkeys(master_key, &binding, &salt)?;
    let tlv = encode_tlv(value, &sk.obf, &sk.perm)?;

    let mut enc = DeflateEncoder::new(Vec::new(), Compression::fast());
    enc.write_all(&tlv).map_err(|_| CryptoError::EncryptFailed)?;
    let deflated = Zeroizing::new(enc.finish().map_err(|_| CryptoError::EncryptFailed)?);
    let bucket_len = choose_bucket(deflated.len())?;

    let mut padded = Zeroizing::new(vec![0u8; bucket_len]);
    padded[..deflated.len()].copy_from_slice(&deflated);
    rng.fill_bytes(&mut padded[deflated.len()..]);

    let mut frame = Zeroizing::new(Vec::with_capacity(INNER_HEADER_LEN + bucket_len + TAG_LEN));
    frame.extend_from_slice(&FRAME_MAGIC);
    frame.push(FRAME_VER);
    frame.push(FRAME_FLAGS);
    frame.extend_from_slice(&(deflated.len() as u32).to_be_bytes());
    frame.extend_from_slice(&(bucket_len as u32).to_be_bytes());
    frame.extend_from_slice(&padded);

    let mut mac = <HmacSha256 as Mac>::new_from_slice(sk.obf.as_ref()).expect("hmac");
    mac.update(&frame);
    frame.extend_from_slice(&mac.finalize().into_bytes());

    let inner_aad = format!("{binding}:inner");
    let inner_ct = XChaCha20Poly1305::new(sk.inner.as_ref().into())
        .encrypt(
            XNonce::from_slice(&inner_nonce),
            Payload {
                msg: &frame,
                aad: inner_aad.as_bytes(),
            },
        )
        .map_err(|_| CryptoError::EncryptFailed)?;

    let mut inner_blob = Vec::with_capacity(NONCE_LEN + inner_ct.len());
    inner_blob.extend_from_slice(&inner_nonce);
    inner_blob.extend_from_slice(&inner_ct);

    let mut prefix = Vec::with_capacity(OUTER_PREFIX_LEN);
    prefix.push(FRAME_VER);
    prefix.push(ctx.key_epoch);
    prefix.push(FRAME_FLAGS);
    prefix.push(0);
    prefix.extend_from_slice(&salt);
    prefix.extend_from_slice(&outer_nonce);

    let mut outer_aad = Vec::with_capacity(binding.len() + 7 + prefix.len());
    outer_aad.extend_from_slice(binding.as_bytes());
    outer_aad.extend_from_slice(b":outer:");
    outer_aad.extend_from_slice(&prefix);

    let outer_ct = XChaCha20Poly1305::new(sk.outer.as_ref().into())
        .encrypt(
            XNonce::from_slice(&outer_nonce),
            Payload {
                msg: &inner_blob,
                aad: &outer_aad,
            },
        )
        .map_err(|_| CryptoError::EncryptFailed)?;

    let mut env = Vec::with_capacity(OUTER_PREFIX_LEN + outer_ct.len());
    env.extend_from_slice(&prefix);
    env.extend_from_slice(&outer_ct);
    Ok(format!("{PREFIX}{}", URL_SAFE_NO_PAD.encode(env)))
}

pub fn unpack_v3(master_key: &[u8; 32], ctx: &PackContext, encoded: &str) -> Result<Value, CryptoError> {
    let b64 = encoded
        .strip_prefix(PREFIX)
        .ok_or_else(|| CryptoError::Protocol("missing bfsp3: prefix".into()))?;
    let env = URL_SAFE_NO_PAD
        .decode(b64.trim().trim_end_matches('='))
        .map_err(|_| CryptoError::InvalidEncoding)?;
    if env.len() < OUTER_PREFIX_LEN + NONCE_LEN + 16 {
        return Err(CryptoError::DecryptFailed);
    }
    let prefix = &env[..OUTER_PREFIX_LEN];
    let outer_ct = &env[OUTER_PREFIX_LEN..];
    if prefix[0] != FRAME_VER || prefix[1] != ctx.key_epoch || prefix[2] != FRAME_FLAGS {
        return Err(CryptoError::DecryptFailed);
    }
    let salt: [u8; SALT_LEN] = prefix[4..4 + SALT_LEN].try_into().unwrap();
    let outer_nonce = &prefix[4 + SALT_LEN..OUTER_PREFIX_LEN];

    let binding = ctx.binding();
    let sk = derive_subkeys(master_key, &binding, &salt)?;
    let mut outer_aad = Vec::with_capacity(binding.len() + 7 + prefix.len());
    outer_aad.extend_from_slice(binding.as_bytes());
    outer_aad.extend_from_slice(b":outer:");
    outer_aad.extend_from_slice(prefix);

    let inner_blob = Zeroizing::new(
        XChaCha20Poly1305::new(sk.outer.as_ref().into())
            .decrypt(
                XNonce::from_slice(outer_nonce),
                Payload {
                    msg: outer_ct,
                    aad: &outer_aad,
                },
            )
            .map_err(|_| CryptoError::DecryptFailed)?,
    );
    if inner_blob.len() < NONCE_LEN + INNER_HEADER_LEN + TAG_LEN {
        return Err(CryptoError::DecryptFailed);
    }
    let inner_aad = format!("{binding}:inner");
    let frame = Zeroizing::new(
        XChaCha20Poly1305::new(sk.inner.as_ref().into())
            .decrypt(
                XNonce::from_slice(&inner_blob[..NONCE_LEN]),
                Payload {
                    msg: &inner_blob[NONCE_LEN..],
                    aad: inner_aad.as_bytes(),
                },
            )
            .map_err(|_| CryptoError::DecryptFailed)?,
    );

    let body_end = frame.len().saturating_sub(TAG_LEN);
    let body = &frame[..body_end];
    let tag = &frame[body_end..];
    let mut mac = <HmacSha256 as Mac>::new_from_slice(sk.obf.as_ref()).expect("hmac");
    mac.update(body);
    mac.verify_slice(tag).map_err(|_| CryptoError::DecryptFailed)?;

    if &body[..4] != FRAME_MAGIC {
        return Err(CryptoError::DecryptFailed);
    }
    let orig_len = u32::from_be_bytes(body[6..10].try_into().unwrap()) as usize;
    let padded_len = u32::from_be_bytes(body[10..14].try_into().unwrap()) as usize;
    if orig_len > padded_len || INNER_HEADER_LEN + orig_len > body.len() {
        return Err(CryptoError::DecryptFailed);
    }

    let mut limited = DeflateDecoder::new(&body[INNER_HEADER_LEN..INNER_HEADER_LEN + orig_len])
        .take((MAX_DEFLATE_BYTES + 1) as u64);
    let mut tlv = Zeroizing::new(Vec::new());
    limited.read_to_end(&mut tlv).map_err(|_| CryptoError::DecryptFailed)?;
    if tlv.len() > MAX_DEFLATE_BYTES {
        return Err(CryptoError::DecryptFailed);
    }
    decode_tlv(&tlv, &sk.obf)
}

pub fn merkle_root(records: &[(&str, &str)]) -> String {
    if records.is_empty() {
        return hex::encode(Sha256::digest(b"bfsp3:empty"));
    }
    let mut sorted = records.to_vec();
    sorted.sort_by(|a, b| a.0.cmp(b.0).then_with(|| a.1.cmp(b.1)));
    let mut level: Vec<[u8; 32]> = sorted
        .into_iter()
        .map(|(id, p)| {
            let mut h = Sha256::new();
            h.update(b"bfsp3:leaf:");
            h.update(id.as_bytes());
            h.update(b":");
            h.update(p.as_bytes());
            h.finalize().into()
        })
        .collect();
    while level.len() > 1 {
        let mut next = Vec::with_capacity(level.len().div_ceil(2));
        let mut i = 0;
        while i < level.len() {
            let l = level[i];
            let r = level.get(i + 1).copied().unwrap_or(l);
            let mut h = Sha256::new();
            h.update(b"bfsp3:node:");
            h.update(l);
            h.update(r);
            next.push(h.finalize().into());
            i += 2;
        }
        level = next;
    }
    hex::encode(level[0])
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn bfsp3_round_trip_and_tamper() {
        let mk = [0x33u8; 32];
        let ctx = PackContext {
            scope: "hub".into(),
            domain: "secrets".into(),
            record_id: "dev-1".into(),
            rev: 1,
            key_epoch: CURRENT_EPOCH,
        };
        let val = json!({"device_id":"d4abc","name":"Pixel","lat":39.63,"lon":-79.95,"extra":"ok"});
        let packed = pack_v3(&mk, &ctx, &val).unwrap();
        assert!(packed.starts_with(PREFIX));
        assert_eq!(unpack_v3(&mk, &ctx, &packed).unwrap(), val);
        let mut wrong = ctx.clone();
        wrong.rev = 2;
        assert!(unpack_v3(&mk, &wrong, &packed).is_err());
    }
}

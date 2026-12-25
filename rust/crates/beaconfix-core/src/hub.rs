use std::collections::HashMap;
use std::sync::{Arc, Mutex};

use base64::{engine::general_purpose::URL_SAFE_NO_PAD, Engine as _};
use chrono::Utc;
use rand::rngs::OsRng;
use rand::RngCore;
use rusqlite::{params, OptionalExtension};
use serde::{Deserialize, Serialize};
use serde_json::{json, Value};
use tokio::sync::broadcast;
use uuid::Uuid;

use beaconfix_crypto::{
    bfs3, bfs4, hybrid_kem_keygen, hybrid_sign_keygen, HybridKemPublicKey, HybridKemSecretKey,
    HybridSigningKey, MasterKey512,
};

use crate::db::{DbError, MasterDb};
use crate::models::{DevicePositionBody, HeartbeatBody, HubSyncBody, JobLeaseRequest, JobResultsBatch};

const FAIL_MAX: usize = 20;
const FAIL_WINDOW_MS: i64 = 10 * 60 * 1000;
const BLOCK_MS: i64 = 15 * 60 * 1000;

#[derive(Debug, Clone, Serialize, Deserialize)]
struct Bfs3ServerKeys {
    sk_b64: String,
    pk_b64: String,
}

#[derive(Clone, Serialize, Deserialize)]
struct Bfs4ServerKeys {
    kem_pk: HybridKemPublicKey,
    kem_sk: HybridKemSecretKey,
    sig_sk: HybridSigningKey,
}

#[derive(Clone)]
pub enum DeviceAuth {
    Bfs4 { root_key: MasterKey512 },
    Bfs3 { root_key: [u8; 32] },
}

#[derive(Clone)]
pub struct Session {
    pub device_id: String,
    pub name: String,
    pub kind: String,
    pub protocol: String,
    pub scopes: Vec<String>,
    pub counter: u64,
    pub auth: DeviceAuth,
}

impl Session {
    pub fn has_scope(&self, scope: &str) -> bool {
        self.scopes.iter().any(|s| s == scope || s == "control")
    }
}

struct FailTracker {
    failures: HashMap<String, Vec<i64>>,
    blocked_until: HashMap<String, i64>,
}

#[derive(Clone)]
pub struct HubEngine {
    pub db: MasterDb,
    pub public_url: String,
    pub lease_secs: i64,
    bfs3_sk: [u8; 32],
    bfs3_pk: [u8; 32],
    bfs4_keys: Arc<Bfs4ServerKeys>,
    fails: Arc<Mutex<FailTracker>>,
    events_tx: broadcast::Sender<Value>,
}

impl HubEngine {
    pub fn new(db: MasterDb, public_url: String, lease_secs: i64) -> Result<Self, DbError> {
        let bfs3_keys = Self::load_or_create_bfs3(&db)?;
        let bfs3_sk: [u8; 32] = bfs3::unb64u(&bfs3_keys.sk_b64)?
            .try_into()
            .map_err(|_| DbError::Msg("bad bfs3 sk".into()))?;
        let bfs3_pk: [u8; 32] = bfs3::unb64u(&bfs3_keys.pk_b64)?
            .try_into()
            .map_err(|_| DbError::Msg("bad bfs3 pk".into()))?;
        let bfs4_keys = Arc::new(Self::load_or_create_bfs4(&db)?);
        let (events_tx, _) = broadcast::channel(256);

        Ok(Self {
            db,
            public_url: if public_url.ends_with('/') {
                public_url
            } else {
                format!("{public_url}/")
            },
            lease_secs: lease_secs.clamp(30, 3600),
            bfs3_sk,
            bfs3_pk,
            bfs4_keys,
            fails: Arc::new(Mutex::new(FailTracker {
                failures: HashMap::new(),
                blocked_until: HashMap::new(),
            })),
            events_tx,
        })
    }

    fn load_or_create_bfs3(db: &MasterDb) -> Result<Bfs3ServerKeys, DbError> {
        if let Some(enc_b64) = db.kv_get("bfs3:server_keys_sealed")? {
            let blob = URL_SAFE_NO_PAD
                .decode(enc_b64)
                .map_err(|_| DbError::Msg("bad sealed bfs3 blob".into()))?;
            let plain = db.open_bytes("kv:bfs3:server_keys", &blob)?;
            return Ok(serde_json::from_slice(&plain)?);
        }
        let (sk, pk) = bfs3::x25519_keygen();
        let keys = Bfs3ServerKeys {
            sk_b64: bfs3::b64u(&sk),
            pk_b64: bfs3::b64u(&pk),
        };
        let sealed = db.seal_bytes("kv:bfs3:server_keys", &serde_json::to_vec(&keys)?)?;
        db.kv_set("bfs3:server_keys_sealed", &URL_SAFE_NO_PAD.encode(sealed))?;
        Ok(keys)
    }

    fn load_or_create_bfs4(db: &MasterDb) -> Result<Bfs4ServerKeys, DbError> {
        if let Some(enc_b64) = db.kv_get("bfs4:server_keys_sealed")? {
            let blob = URL_SAFE_NO_PAD
                .decode(enc_b64)
                .map_err(|_| DbError::Msg("bad sealed bfs4 blob".into()))?;
            let plain = db.open_bytes("kv:bfs4:server_keys", &blob)?;
            return Ok(serde_json::from_slice(&plain)?);
        }
        let (kem_pk, kem_sk) = hybrid_kem_keygen()?;
        let sig_sk = hybrid_sign_keygen()?;
        let keys = Bfs4ServerKeys {
            kem_pk,
            kem_sk,
            sig_sk,
        };
        let sealed = db.seal_bytes("kv:bfs4:server_keys", &serde_json::to_vec(&keys)?)?;
        db.kv_set("bfs4:server_keys_sealed", &URL_SAFE_NO_PAD.encode(sealed))?;
        Ok(keys)
    }

    pub fn bfs4_fingerprint(&self) -> String {
        bfs4::server_fingerprint(&self.bfs4_keys.kem_pk, &self.bfs4_keys.sig_sk.public)
    }

    pub fn bfs3_fingerprint(&self) -> String {
        bfs3::fingerprint(&self.bfs3_pk)
    }

    pub fn subscribe_events(&self) -> broadcast::Receiver<Value> {
        self.events_tx.subscribe()
    }

    pub fn is_blocked(&self, ip: &str) -> bool {
        let now = Utc::now().timestamp_millis();
        let mut f = self.fails.lock().unwrap();
        if let Some(&until) = f.blocked_until.get(ip) {
            if now < until {
                return true;
            }
            f.blocked_until.remove(ip);
        }
        false
    }

    pub fn note_failure(&self, ip: &str) {
        let now = Utc::now().timestamp_millis();
        let mut f = self.fails.lock().unwrap();
        let hit_limit = {
            let entry = f.failures.entry(ip.to_string()).or_default();
            entry.retain(|&ts| now - ts <= FAIL_WINDOW_MS);
            entry.push(now);
            if entry.len() >= FAIL_MAX {
                entry.clear();
                true
            } else {
                false
            }
        };
        if hit_limit {
            f.blocked_until.insert(ip.to_string(), now + BLOCK_MS);
        }
    }

    pub fn create_invite(
        &self,
        name: &str,
        kind: &str,
        protocol: &str,
        scopes: &[String],
        minutes: i64,
        invited_by: &str,
    ) -> Result<Value, DbError> {
        let proto = if protocol.eq_ignore_ascii_case("bfs3") {
            "bfs3"
        } else {
            "bfs4"
        };
        let mut secret = [0u8; 32];
        OsRng.fill_bytes(&mut secret);
        let mut id_bytes = [0u8; 8];
        OsRng.fill_bytes(&mut id_bytes);
        let invite_id = hex::encode(id_bytes);
        let expires = Utc::now().timestamp() + minutes.clamp(1, 1440) * 60;
        let scopes_json = serde_json::to_string(scopes)?;
        let secret_sealed = URL_SAFE_NO_PAD.encode(self.db.seal_bytes(&format!("invite:{invite_id}"), &secret)?);

        self.db.with_conn(|conn| {
            conn.execute(
                "INSERT INTO hub_invites(id, name, kind, protocol, by_device, scopes_json, secret_sealed, expires_s, used)
                 VALUES(?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, 0)",
                params![invite_id, name, kind, proto, invited_by, scopes_json, secret_sealed, expires],
            )?;
            Ok(())
        })?;

        let invite_str = if proto == "bfs4" {
            let inv = bfs4::InviteV4 {
                v: 4,
                u: self.public_url.clone(),
                s_kem: self.bfs4_keys.kem_pk.clone(),
                s_sig: self.bfs4_keys.sig_sk.public.clone(),
                i: invite_id.clone(),
                k: URL_SAFE_NO_PAD.encode(secret),
                e: expires,
            };
            inv.encode()?
        } else {
            let inv = bfs3::Invite {
                u: self.public_url.clone(),
                s: bfs3::b64u(&self.bfs3_pk),
                i: invite_id.clone(),
                k: bfs3::b64u(&secret),
                e: expires,
            };
            inv.encode()?
        };

        self.db.append_audit(
            "hub",
            invited_by,
            "invite.create",
            &json!({"invite_id": invite_id, "name": name, "kind": kind, "protocol": proto}),
        )?;

        Ok(json!({
            "invite": invite_str,
            "inviteId": invite_id,
            "protocol": proto,
            "fingerprint": if proto == "bfs4" { self.bfs4_fingerprint() } else { self.bfs3_fingerprint() },
            "expires": expires,
        }))
    }

    pub fn enroll_bfs4(&self, req: &bfs4::EnrollRequestV4, ip: &str) -> Result<bfs4::EnrollResponseV4, DbError> {
        let now_s = Utc::now().timestamp();
        let rec: Option<(String, String, String, String, i64, i32)> = self.db.with_conn(|conn| {
            Ok(conn
                .query_row(
                    "SELECT name, kind, scopes_json, secret_sealed, expires_s, used
                     FROM hub_invites WHERE id = ?1 AND protocol = 'bfs4'",
                    params![req.invite_id],
                    |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?, r.get(4)?, r.get(5)?)),
                )
                .optional()?)
        })?;
        let Some((_, _, scopes_json, secret_sealed, expires_s, used)) = rec else {
            self.note_failure(ip);
            return Err(DbError::Msg("enrolment refused".into()));
        };
        if used != 0 || now_s > expires_s {
            self.note_failure(ip);
            return Err(DbError::Msg("enrolment refused".into()));
        }
        let secret_blob = URL_SAFE_NO_PAD
            .decode(secret_sealed)
            .map_err(|_| DbError::Msg("enrolment refused".into()))?;
        let secret = self.db.open_bytes(&format!("invite:{}", req.invite_id), &secret_blob)?;

        let (dev_id, rk, resp) = bfs4::server_enroll_verify_and_derive(
            &self.bfs4_keys.kem_pk,
            &self.bfs4_keys.kem_sk,
            &self.bfs4_keys.sig_sk,
            &secret,
            req,
            now_s,
        )
        .map_err(|_| {
            self.note_failure(ip);
            DbError::Msg("enrolment refused".into())
        })?;

        let auth_payload = json!({
            "root_key_b64": rk.to_b64u().as_str(),
            "device_sig_pk": req.device_sig_pk,
        });
        let auth_sealed = URL_SAFE_NO_PAD.encode(
            self.db.seal_bytes(&format!("dev:{dev_id}"), &serde_json::to_vec(&auth_payload)?)?,
        );
        let now_iso = Utc::now().to_rfc3339();
        self.db.with_conn(|conn| {
            conn.execute("UPDATE hub_invites SET used = 1 WHERE id = ?1", params![req.invite_id])?;
            conn.execute(
                "INSERT INTO hub_devices(id, name, kind, protocol, scopes_json, auth_json, created_at, last_seen, last_ip, revoked)
                 VALUES(?1, ?2, ?3, 'bfs4', ?4, ?5, ?6, ?6, ?7, 0)
                 ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name, kind = excluded.kind, scopes_json = excluded.scopes_json,
                    auth_json = excluded.auth_json, last_seen = excluded.last_seen,
                    last_ip = excluded.last_ip, revoked = 0",
                params![dev_id, req.name, req.kind, scopes_json, auth_sealed, now_iso, ip],
            )?;
            Ok(())
        })?;
        self.db.append_audit(
            "hub",
            &dev_id,
            "device.enroll.bfs4",
            &json!({"name": req.name, "kind": req.kind, "ip": ip}),
        )?;
        Ok(resp)
    }

    pub fn enroll_bfs3(&self, body: &Value, ip: &str) -> Result<Value, DbError> {
        let invite_id = body.get("inviteId").and_then(|v| v.as_str()).unwrap_or("");
        let name = body.get("name").and_then(|v| v.as_str()).unwrap_or("");
        let kind = body.get("kind").and_then(|v| v.as_str()).unwrap_or("");
        let pub_b64 = body.get("pub").and_then(|v| v.as_str()).unwrap_or("");
        let ts = body.get("ts").and_then(|v| v.as_i64()).unwrap_or(0);
        let mac = body.get("mac").and_then(|v| v.as_str()).unwrap_or("");

        let now_s = Utc::now().timestamp();
        if (now_s - ts).abs() > bfs3::TIME_WINDOW_S {
            self.note_failure(ip);
            return Err(DbError::Msg("enrolment refused".into()));
        }
        let rec: Option<(String, String, i64, i32)> = self.db.with_conn(|conn| {
            Ok(conn
                .query_row(
                    "SELECT scopes_json, secret_sealed, expires_s, used FROM hub_invites WHERE id = ?1 AND protocol = 'bfs3'",
                    params![invite_id],
                    |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?)),
                )
                .optional()?)
        })?;
        let Some((scopes_json, secret_sealed, expires_s, used)) = rec else {
            self.note_failure(ip);
            return Err(DbError::Msg("enrolment refused".into()));
        };
        if used != 0 || now_s > expires_s {
            self.note_failure(ip);
            return Err(DbError::Msg("enrolment refused".into()));
        }
        let secret_blob = URL_SAFE_NO_PAD
            .decode(secret_sealed)
            .map_err(|_| DbError::Msg("enrolment refused".into()))?;
        let secret = self.db.open_bytes(&format!("invite:{invite_id}"), &secret_blob)?;
        let expected_mac = bfs3::enroll_mac(&secret, invite_id, name, kind, pub_b64, ts);
        if !bfs3::ct_eq_str(&expected_mac, &mac.to_ascii_lowercase()) {
            self.note_failure(ip);
            return Err(DbError::Msg("enrolment refused".into()));
        }
        let dev_pub: [u8; 32] = bfs3::unb64u(pub_b64)?
            .try_into()
            .map_err(|_| DbError::Msg("enrolment refused".into()))?;
        let shared = bfs3::x25519_shared(&self.bfs3_sk, &dev_pub)?;
        let rk = bfs3::root_key(&shared, &self.bfs3_pk, &dev_pub);
        let dev_id = bfs3::device_id(&dev_pub);
        let proof = bfs3::enroll_proof(&rk, &dev_id);

        let auth_payload = json!({ "pub_b64": pub_b64 });
        let auth_sealed = URL_SAFE_NO_PAD.encode(
            self.db.seal_bytes(&format!("dev:{dev_id}"), &serde_json::to_vec(&auth_payload)?)?,
        );
        let now_iso = Utc::now().to_rfc3339();
        self.db.with_conn(|conn| {
            conn.execute("UPDATE hub_invites SET used = 1 WHERE id = ?1", params![invite_id])?;
            conn.execute(
                "INSERT INTO hub_devices(id, name, kind, protocol, scopes_json, auth_json, created_at, last_seen, last_ip, revoked)
                 VALUES(?1, ?2, ?3, 'bfs3', ?4, ?5, ?6, ?6, ?7, 0)
                 ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name, kind = excluded.kind, scopes_json = excluded.scopes_json,
                    auth_json = excluded.auth_json, last_seen = excluded.last_seen,
                    last_ip = excluded.last_ip, revoked = 0",
                params![dev_id, name, kind, scopes_json, auth_sealed, now_iso, ip],
            )?;
            Ok(())
        })?;
        self.db.append_audit(
            "hub",
            &dev_id,
            "device.enroll.bfs3",
            &json!({"name": name, "kind": kind, "ip": ip}),
        )?;

        Ok(json!({
            "deviceId": dev_id,
            "fingerprint": self.bfs3_fingerprint(),
            "proof": proof,
        }))
    }

    pub fn open_bfs4_request(
        &self,
        method: &str,
        target: &str,
        dev_id: &str,
        counter: u64,
        ts: i64,
        sealed: &[u8],
        ip: &str,
    ) -> Result<(Session, Vec<u8>), DbError> {
        let now_s = Utc::now().timestamp();
        if (now_s - ts).abs() > bfs4::TIME_WINDOW_S {
            self.note_failure(ip);
            return Err(DbError::Msg("unauthorized".into()));
        }
        let rec: Option<(String, String, String, String, i32, String)> = self.db.with_conn(|conn| {
            Ok(conn
                .query_row(
                    "SELECT name, kind, scopes_json, auth_json, revoked, replay_win
                     FROM hub_devices WHERE id = ?1 AND protocol = 'bfs4'",
                    params![dev_id],
                    |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?, r.get(4)?, r.get(5)?)),
                )
                .optional()?)
        })?;
        let Some((name, kind, scopes_json, auth_sealed, revoked, replay_str)) = rec else {
            self.note_failure(ip);
            return Err(DbError::Msg("unauthorized".into()));
        };
        if revoked != 0 {
            self.note_failure(ip);
            return Err(DbError::Msg("unauthorized".into()));
        }
        let auth_blob = URL_SAFE_NO_PAD
            .decode(auth_sealed)
            .map_err(|_| DbError::Msg("unauthorized".into()))?;
        let auth_json: Value =
            serde_json::from_slice(&self.db.open_bytes(&format!("dev:{dev_id}"), &auth_blob)?)?;
        let rk = MasterKey512::from_b64u(auth_json["root_key_b64"].as_str().unwrap_or(""))?;
        let plain = bfs4::open_request(&rk, dev_id, method, target, counter, ts, sealed).map_err(|_| {
            self.note_failure(ip);
            DbError::Msg("unauthorized".into())
        })?;

        let mut win = bfs4::ReplayWindow::load_str(&replay_str);
        if !win.accept(counter) {
            self.note_failure(ip);
            return Err(DbError::Msg("unauthorized".into()));
        }
        let now_iso = Utc::now().to_rfc3339();
        self.db.with_conn(|conn| {
            conn.execute(
                "UPDATE hub_devices SET replay_win = ?1, last_seen = ?2, last_ip = ?3 WHERE id = ?4",
                params![win.save_str(), now_iso, ip, dev_id],
            )?;
            Ok(())
        })?;

        let scopes: Vec<String> = serde_json::from_str(&scopes_json).unwrap_or_default();
        Ok((
            Session {
                device_id: dev_id.to_string(),
                name,
                kind,
                protocol: "bfs4".to_string(),
                scopes,
                counter,
                auth: DeviceAuth::Bfs4 { root_key: rk },
            },
            plain,
        ))
    }

    #[allow(clippy::too_many_arguments)]
    pub fn open_bfs3_request(
        &self,
        method: &str,
        target: &str,
        dev_id: &str,
        counter: u64,
        ts: i64,
        nonce_b64: &str,
        sealed: &[u8],
        ip: &str,
    ) -> Result<(Session, Vec<u8>), DbError> {
        let now_s = Utc::now().timestamp();
        if (now_s - ts).abs() > bfs3::TIME_WINDOW_S {
            self.note_failure(ip);
            return Err(DbError::Msg("unauthorized".into()));
        }
        let rec: Option<(String, String, String, String, i32, String)> = self.db.with_conn(|conn| {
            Ok(conn
                .query_row(
                    "SELECT name, kind, scopes_json, auth_json, revoked, replay_win
                     FROM hub_devices WHERE id = ?1 AND protocol = 'bfs3'",
                    params![dev_id],
                    |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?, r.get(4)?, r.get(5)?)),
                )
                .optional()?)
        })?;
        let Some((name, kind, scopes_json, auth_sealed, revoked, replay_str)) = rec else {
            self.note_failure(ip);
            return Err(DbError::Msg("unauthorized".into()));
        };
        if revoked != 0 {
            self.note_failure(ip);
            return Err(DbError::Msg("unauthorized".into()));
        }
        let auth_blob = URL_SAFE_NO_PAD
            .decode(auth_sealed)
            .map_err(|_| DbError::Msg("unauthorized".into()))?;
        let auth_json: Value =
            serde_json::from_slice(&self.db.open_bytes(&format!("dev:{dev_id}"), &auth_blob)?)?;
        let dev_pub: [u8; 32] = bfs3::unb64u(auth_json["pub_b64"].as_str().unwrap_or(""))?
            .try_into()
            .map_err(|_| DbError::Msg("unauthorized".into()))?;
        let shared = bfs3::x25519_shared(&self.bfs3_sk, &dev_pub)?;
        let rk = bfs3::root_key(&shared, &self.bfs3_pk, &dev_pub);
        let nonce: [u8; 12] = bfs3::unb64u(nonce_b64)?
            .try_into()
            .map_err(|_| DbError::Msg("unauthorized".into()))?;
        let plain = bfs3::open_request(&rk, dev_id, method, target, counter, ts, &nonce, sealed)
            .map_err(|_| {
                self.note_failure(ip);
                DbError::Msg("unauthorized".into())
            })?;

        let mut win = bfs4::ReplayWindow::load_str(&replay_str);
        if !win.accept(counter) {
            self.note_failure(ip);
            return Err(DbError::Msg("unauthorized".into()));
        }
        let now_iso = Utc::now().to_rfc3339();
        self.db.with_conn(|conn| {
            conn.execute(
                "UPDATE hub_devices SET replay_win = ?1, last_seen = ?2, last_ip = ?3 WHERE id = ?4",
                params![win.save_str(), now_iso, ip, dev_id],
            )?;
            Ok(())
        })?;

        let scopes: Vec<String> = serde_json::from_str(&scopes_json).unwrap_or_default();
        Ok((
            Session {
                device_id: dev_id.to_string(),
                name,
                kind,
                protocol: "bfs3".to_string(),
                scopes,
                counter,
                auth: DeviceAuth::Bfs3 { root_key: *rk },
            },
            plain,
        ))
    }

    pub fn dispatch(&self, s: &Session, method: &str, route: &str, query: &HashMap<String, String>, body: &[u8]) -> (u16, Value) {
        let m = method.to_ascii_uppercase();
        // Scope enforcement
        let needed_scope = match (m.as_str(), route) {
            ("GET", "db/export") => "control",
            ("GET", _) => "read",
            ("POST", "db/sync" | "db/observations" | "db/fixes" | "devices/position" | "anchors" | "ranging" | "flock/sighting" | "nodes/heartbeat" | "jobs/lease" | "jobs/results") => "sync",
            ("POST", r) if r.starts_with("jobs/") && r.ends_with("/result") => "sync",
            ("DELETE", r) if r.starts_with("anchors/") => "sync",
            _ => "control",
        };
        if !s.has_scope(needed_scope) {
            return (403, json!({"error": "insufficient scope"}));
        }

        match (m.as_str(), route) {
            ("GET", "hello") => (
                200,
                json!({
                    "name": "BeaconFix Hub (Rust)",
                    "hostname": "beaconfix-hub",
                    "version": env!("CARGO_PKG_VERSION"),
                    "protocol": s.protocol,
                    "pq": "ML-KEM-1024+X25519 / ML-DSA-87+Ed25519 / XChaCha20+AES256GCM",
                    "features": ["sync", "anchors", "whoami", "plate-events", "heatmap", "bfs4", "bfs3"],
                }),
            ),
            ("GET", "devices/me") => (
                200,
                json!({"id": s.device_id, "name": s.name, "kind": s.kind, "protocol": s.protocol, "scopes": s.scopes}),
            ),
            ("GET", "state") => {
                let stats = self.db.stats().unwrap_or_else(|_| json!({}));
                (200, json!({"hub": true, "protocol": s.protocol, "stats": stats}))
            }
            ("GET", "db/stats") => (200, self.db.stats().unwrap_or_else(|_| json!({}))),
            ("GET", "db/changes") => {
                let since = query.get("since").and_then(|v| v.parse::<i64>().ok()).unwrap_or(0);
                let limit = query.get("limit").and_then(|v| v.parse::<usize>().ok()).unwrap_or(1000);
                match self.db.changes_since(since, limit) {
                    Ok(v) => (200, v),
                    Err(e) => (500, json!({"error": e.to_string()})),
                }
            }
            ("POST", "db/sync") => {
                let Ok(payload) = serde_json::from_slice::<HubSyncBody>(body) else {
                    return (400, json!({"error": "invalid sync JSON"}));
                };
                let dev = if payload.device.is_empty() { &s.name } else { &payload.device };
                let (obs_n, jobs) = self.db.ingest_observations(dev, &payload.observations).unwrap_or((0, vec![]));
                for (bssid, wm) in jobs {
                    let _ = self.enqueue_job("refit", &bssid, wm);
                }
                let fixes_n = self.db.ingest_fixes(dev, &payload.fixes).unwrap_or(0);
                let anchors_n = payload
                    .anchors
                    .as_deref()
                    .map(|a| self.db.ingest_anchors(a).unwrap_or(0))
                    .unwrap_or(0);
                let plates_n = payload
                    .plate_events
                    .as_deref()
                    .map(|p| self.db.ingest_plate_events(p).unwrap_or(0))
                    .unwrap_or(0);
                let nd_n = payload
                    .node_detections
                    .as_deref()
                    .map(|n| self.db.ingest_node_detections(dev, n).unwrap_or(0))
                    .unwrap_or(0);
                (
                    200,
                    json!({
                        "ok": true,
                        "accepted": {
                            "observations": obs_n,
                            "fixes": fixes_n,
                            "anchors": anchors_n,
                            "plateEvents": plates_n,
                            "nodeDetections": nd_n,
                        },
                        "cursor": self.db.current_seq().unwrap_or(0).to_string(),
                    }),
                )
            }
            ("POST", "devices/position") => {
                let Ok(pos) = serde_json::from_slice::<DevicePositionBody>(body) else {
                    return (400, json!({"error": "invalid position JSON"}));
                };
                if let Err(e) = self.db.set_device_position(&s.name, &s.kind, &pos) {
                    return (500, json!({"error": e.to_string()}));
                }
                let _ = self.events_tx.send(json!({"type": "device_position", "data": {"device": s.name, "lat": pos.lat, "lon": pos.lon}}));
                (200, json!({"ok": true}))
            }
            ("GET", "devices/positions") => {
                let devices = self.db.list_device_positions().unwrap_or_default();
                (200, json!({"devices": devices}))
            }
            ("GET", "routes/heatmap") => {
                let limit = query.get("limit").and_then(|v| v.parse::<usize>().ok()).unwrap_or(15_000);
                let pts = self.db.route_heatmap(limit).unwrap_or_default();
                let count = pts.len();
                (200, json!({"points": pts, "count": count}))
            }
            ("POST", "nodes/heartbeat") => {
                let hb: HeartbeatBody = serde_json::from_slice(body).unwrap_or_default();
                let now_iso = Utc::now().to_rfc3339();
                let caps_str = serde_json::to_string(&hb.capabilities).unwrap_or_else(|_| "{}".into());
                let _ = self.db.with_conn(|conn| {
                    conn.execute(
                        "UPDATE hub_devices SET caps_json = ?1, caps_time = ?2, last_seen = ?2 WHERE id = ?3",
                        params![caps_str, now_iso, s.device_id],
                    )?;
                    Ok(())
                });
                (
                    200,
                    json!({
                        "ok": true,
                        "pending": self.pending_jobs(),
                        "time": Utc::now().timestamp(),
                        "leaseSeconds": self.lease_secs,
                    }),
                )
            }
            ("GET", "jobs") => (200, self.jobs_status()),
            ("POST", "jobs/lease") => {
                let req: JobLeaseRequest = serde_json::from_slice(body).unwrap_or_default();
                (200, self.lease_jobs(s, &req))
            }
            ("POST", "jobs/results") => {
                let Ok(batch) = serde_json::from_slice::<JobResultsBatch>(body) else {
                    return (400, json!({"error": "invalid results JSON"}));
                };
                let mut accepted = 0usize;
                let mut results = Vec::new();
                for entry in batch.results {
                    let (st, val) = self.submit_job(s, &entry.id, &entry.lease, entry.result.as_ref(), entry.error.as_deref());
                    if val.get("accepted").and_then(|v| v.as_bool()) == Some(true) {
                        accepted += 1;
                    }
                    results.push(json!({"id": entry.id, "status": st, "detail": val}));
                }
                (200, json!({"results": results, "accepted": accepted}))
            }
            ("POST", r) if r.starts_with("jobs/") && r.ends_with("/result") => {
                let id = &r[5..r.len() - 7];
                let Ok(val) = serde_json::from_slice::<Value>(body) else {
                    return (400, json!({"error": "invalid JSON"}));
                };
                let lease = val.get("lease").and_then(|v| v.as_str()).unwrap_or("");
                let err = val.get("error").and_then(|v| v.as_str());
                self.submit_job(s, id, lease, val.get("result"), err)
            }
            ("POST", "hub/invites") => {
                if !matches!(s.kind.as_str(), "desktop" | "laptop" | "node") {
                    return (403, json!({"error": "only desktops/nodes may mint invites"}));
                }
                let Ok(v) = serde_json::from_slice::<Value>(body) else {
                    return (400, json!({"error": "invalid JSON"}));
                };
                let name = v.get("name").and_then(|x| x.as_str()).unwrap_or("Android phone");
                let kind = v.get("kind").and_then(|x| x.as_str()).unwrap_or("android");
                let proto = v.get("protocol").and_then(|x| x.as_str()).unwrap_or("bfs4");
                match self.create_invite(name, kind, proto, &s.scopes, 15, &s.device_id) {
                    Ok(inv) => (200, inv),
                    Err(e) => (500, json!({"error": e.to_string()})),
                }
            }
            _ => (404, json!({"error": format!("unknown route: {route}")})),
        }
    }

    pub fn enqueue_job(&self, jtype: &str, key: &str, watermark: i64) -> Result<(), DbError> {
        let now_s = Utc::now().timestamp();
        let id = Uuid::new_v4().simple().to_string();
        self.db.with_conn(|conn| {
            conn.execute(
                "INSERT INTO hub_jobs(id, type, job_key, watermark, created_s)
                 VALUES(?1, ?2, ?3, ?4, ?5)
                 ON CONFLICT(type, job_key) DO UPDATE SET watermark = MAX(hub_jobs.watermark, excluded.watermark)",
                params![id, jtype, key, watermark, now_s],
            )?;
            Ok(())
        })
    }

    pub fn pending_jobs(&self) -> i64 {
        self.db
            .with_conn(|conn| {
                Ok(conn
                    .query_row("SELECT COUNT(*) FROM hub_jobs WHERE lease = ''", [], |r| r.get(0))
                    .unwrap_or(0))
            })
            .unwrap_or(0)
    }

    fn jobs_status(&self) -> Value {
        let (queued, leased) = self
            .db
            .with_conn(|conn| {
                let q: i64 = conn
                    .query_row("SELECT COUNT(*) FROM hub_jobs WHERE lease = ''", [], |r| r.get(0))
                    .unwrap_or(0);
                let l: i64 = conn
                    .query_row("SELECT COUNT(*) FROM hub_jobs WHERE lease != ''", [], |r| r.get(0))
                    .unwrap_or(0);
                Ok((q, l))
            })
            .unwrap_or((0, 0));
        json!({"queued": queued, "leased": leased, "leaseSeconds": self.lease_secs})
    }

    fn lease_jobs(&self, s: &Session, req: &JobLeaseRequest) -> Value {
        let now_s = Utc::now().timestamp();
        let max_n = req.max.unwrap_or(100).clamp(1, 200);
        let cursor = req.cursor.unwrap_or(i64::MAX);
        let mut leased = Vec::new();
        let _ = self.db.with_conn(|conn| {
            // Reclaim expired leases
            conn.execute(
                "UPDATE hub_jobs SET lease = '', leased_by = '', lease_expires_s = 0 WHERE lease != '' AND lease_expires_s < ?1",
                params![now_s],
            )?;
            let mut stmt = conn.prepare(
                "SELECT id, type, job_key, watermark, tried_by_json
                 FROM hub_jobs WHERE lease = '' AND watermark <= ?1 ORDER BY created_s ASC LIMIT ?2",
            )?;
            let candidates: Vec<(String, String, String, i64, String)> = stmt
                .query_map(params![cursor, max_n as i64], |r| {
                    Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?, r.get(4)?))
                })?
                .filter_map(Result::ok)
                .collect();
            for (id, jtype, key, wm, tried_json) in candidates {
                if !req.types.is_empty() && !req.types.iter().any(|t| t == &jtype) {
                    continue;
                }
                let tried: Vec<String> = serde_json::from_str(&tried_json).unwrap_or_default();
                if tried.iter().any(|d| d == &s.device_id) {
                    continue;
                }
                let lease = Uuid::new_v4().simple().to_string();
                let exp = now_s + self.lease_secs;
                conn.execute(
                    "UPDATE hub_jobs SET lease = ?1, leased_by = ?2, lease_expires_s = ?3, lease_watermark = ?4, attempts = attempts + 1
                     WHERE id = ?5",
                    params![lease, s.device_id, exp, wm, id],
                )?;
                leased.push(json!({"id": id, "lease": lease, "type": jtype, "key": key, "watermark": wm, "expires": exp}));
            }
            Ok(())
        });
        json!({
            "jobs": leased,
            "leaseSeconds": self.lease_secs,
            "pending": self.pending_jobs(),
            "time": now_s,
        })
    }

    fn submit_job(
        &self,
        s: &Session,
        job_id: &str,
        lease: &str,
        result: Option<&Value>,
        err: Option<&str>,
    ) -> (u16, Value) {
        let row: Option<(String, String, i64, i64, i32, String)> = self
            .db
            .with_conn(|conn| {
                Ok(conn
                    .query_row(
                        "SELECT lease, leased_by, watermark, lease_watermark, attempts, tried_by_json
                         FROM hub_jobs WHERE id = ?1",
                        params![job_id],
                        |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?, r.get(4)?, r.get(5)?)),
                    )
                    .optional()?)
            })
            .unwrap_or(None);
        let Some((cur_lease, leased_by, wm, lease_wm, attempts, tried_json)) = row else {
            return (409, json!({"error": "lease expired or superseded"}));
        };
        if cur_lease != lease || leased_by != s.device_id {
            return (409, json!({"error": "lease expired or superseded"}));
        }
        if err.is_some() || result.is_none() {
            let mut tried: Vec<String> = serde_json::from_str(&tried_json).unwrap_or_default();
            tried.push(s.device_id.clone());
            let _ = self.db.with_conn(|conn| {
                if attempts >= 5 {
                    conn.execute("DELETE FROM hub_jobs WHERE id = ?1", params![job_id])?;
                } else {
                    conn.execute(
                        "UPDATE hub_jobs SET lease = '', leased_by = '', tried_by_json = ?1 WHERE id = ?2",
                        params![serde_json::to_string(&tried).unwrap_or_else(|_| "[]".into()), job_id],
                    )?;
                }
                conn.execute("UPDATE hub_devices SET jobs_failed = jobs_failed + 1 WHERE id = ?1", params![s.device_id])?;
                Ok(())
            });
            return (200, json!({"accepted": false, "dropped": attempts >= 5}));
        }
        let requeued = wm > lease_wm;
        let _ = self.db.with_conn(|conn| {
            if requeued {
                conn.execute(
                    "UPDATE hub_jobs SET lease = '', leased_by = '', lease_expires_s = 0 WHERE id = ?1",
                    params![job_id],
                )?;
            } else {
                conn.execute("DELETE FROM hub_jobs WHERE id = ?1", params![job_id])?;
            }
            conn.execute("UPDATE hub_devices SET jobs_done = jobs_done + 1 WHERE id = ?1", params![s.device_id])?;
            Ok(())
        });
        (200, json!({"accepted": true, "requeued": requeued}))
    }

    pub fn devices_json(&self) -> Result<Value, DbError> {
        self.db.with_conn(|conn| {
            let mut stmt = conn.prepare(
                "SELECT id, name, kind, protocol, scopes_json, created_at, last_seen, last_ip, revoked, caps_json, jobs_done, jobs_failed
                 FROM hub_devices ORDER BY created_at DESC",
            )?;
            let rows = stmt
                .query_map([], |r| {
                    let scopes: Vec<String> = serde_json::from_str(&r.get::<_, String>(4)?).unwrap_or_default();
                    let caps: Value = serde_json::from_str(&r.get::<_, String>(9)?).unwrap_or_else(|_| json!({}));
                    Ok(json!({
                        "id": r.get::<_, String>(0)?,
                        "name": r.get::<_, String>(1)?,
                        "kind": r.get::<_, String>(2)?,
                        "protocol": r.get::<_, String>(3)?,
                        "scopes": scopes,
                        "created": r.get::<_, String>(5)?,
                        "lastSeen": r.get::<_, Option<String>>(6)?,
                        "lastIp": r.get::<_, String>(7)?,
                        "revoked": r.get::<_, i32>(8)? != 0,
                        "capabilities": caps,
                        "jobsDone": r.get::<_, i32>(10)?,
                        "jobsFailed": r.get::<_, i32>(11)?,
                    }))
                })?
                .filter_map(Result::ok)
                .collect::<Vec<_>>();
            Ok(Value::Array(rows))
        })
    }

    pub fn revoke(&self, id_or_name: &str) -> Result<bool, DbError> {
        let ch = self.db.with_conn(|conn| {
            Ok(conn.execute(
                "UPDATE hub_devices SET revoked = 1 WHERE id = ?1 OR name = ?1",
                params![id_or_name],
            )?)
        })?;
        if ch > 0 {
            self.db.append_audit("hub", "admin", "device.revoke", &json!({"target": id_or_name}))?;
        }
        Ok(ch > 0)
    }

    pub fn status_json(&self) -> Result<Value, DbError> {
        Ok(json!({
            "ok": true,
            "publicUrl": self.public_url,
            "protocols": ["bfs4", "bfs3"],
            "pq": {
                "kem": "ML-KEM-1024+X25519",
                "sig": "ML-DSA-87+Ed25519",
                "aead": "XChaCha20-Poly1305+AES-256-GCM",
                "kdf": "HKDF-SHA-512",
                "fingerprint": self.bfs4_fingerprint(),
            },
            "bfs3Fingerprint": self.bfs3_fingerprint(),
            "stats": self.db.stats()?,
            "jobs": self.jobs_status(),
        }))
    }
}

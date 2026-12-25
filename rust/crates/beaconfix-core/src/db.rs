use std::path::Path;
use std::sync::{Arc, Mutex};

use chrono::Utc;
use rusqlite::{params, Connection, OptionalExtension};
use serde_json::{json, Value};

use beaconfix_crypto::{compute_audit_hash, MasterKey512};

use crate::models::{DevicePositionBody, FixDto, NodeDetectionDto, ObservationDto, RoutePointDto};

#[derive(Debug, thiserror::Error)]
pub enum DbError {
    #[error("sqlite error: {0}")]
    Sql(#[from] rusqlite::Error),
    #[error("io error: {0}")]
    Io(#[from] std::io::Error),
    #[error("crypto error: {0}")]
    Crypto(#[from] beaconfix_crypto::CryptoError),
    #[error("json error: {0}")]
    Json(#[from] serde_json::Error),
    #[error("{0}")]
    Msg(String),
}

#[derive(Clone)]
pub struct MasterDb {
    conn: Arc<Mutex<Connection>>,
    key: Arc<MasterKey512>,
}

impl MasterDb {
    pub fn open(path: &Path, key: MasterKey512) -> Result<Self, DbError> {
        if let Some(parent) = path.parent() {
            std::fs::create_dir_all(parent)?;
        }
        let conn = Connection::open(path)?;
        conn.execute_batch(
            "PRAGMA journal_mode = WAL;
             PRAGMA synchronous = NORMAL;
             PRAGMA busy_timeout = 5000;
             PRAGMA foreign_keys = ON;",
        )?;
        let db = Self {
            conn: Arc::new(Mutex::new(conn)),
            key: Arc::new(key),
        };
        db.migrate()?;
        Ok(db)
    }

    pub fn open_memory(key: MasterKey512) -> Result<Self, DbError> {
        let conn = Connection::open_in_memory()?;
        let db = Self {
            conn: Arc::new(Mutex::new(conn)),
            key: Arc::new(key),
        };
        db.migrate()?;
        Ok(db)
    }

    pub fn master_key(&self) -> &MasterKey512 {
        &self.key
    }

    fn migrate(&self) -> Result<(), DbError> {
        let conn = self.conn.lock().unwrap();
        conn.execute_batch(
            "
            CREATE TABLE IF NOT EXISTS kv (
                k TEXT PRIMARY KEY,
                v TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS aps (
                bssid TEXT PRIMARY KEY,
                ssid TEXT NOT NULL DEFAULT '',
                freq INTEGER NOT NULL DEFAULT 0,
                lat REAL,
                lon REAL,
                acc REAL,
                source TEXT NOT NULL DEFAULT '',
                home INTEGER NOT NULL DEFAULT 0,
                travelling INTEGER NOT NULL DEFAULT 0,
                security TEXT NOT NULL DEFAULT '',
                fit_json TEXT,
                seq INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS observations (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                bssid TEXT NOT NULL,
                device TEXT NOT NULL DEFAULT '',
                dbm INTEGER NOT NULL DEFAULT -80,
                lat REAL NOT NULL,
                lon REAL NOT NULL,
                acc REAL NOT NULL,
                time TEXT NOT NULL,
                source TEXT NOT NULL DEFAULT '',
                range_m REAL,
                range_sd REAL,
                seq INTEGER NOT NULL DEFAULT 0,
                UNIQUE(bssid, time, device)
            );
            CREATE INDEX IF NOT EXISTS idx_obs_seq ON observations(seq);
            CREATE TABLE IF NOT EXISTS fixes (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                device TEXT NOT NULL DEFAULT '',
                lat REAL NOT NULL,
                lon REAL NOT NULL,
                acc REAL NOT NULL DEFAULT 0,
                time TEXT NOT NULL,
                source TEXT NOT NULL DEFAULT '',
                provider TEXT NOT NULL DEFAULT '',
                place TEXT NOT NULL DEFAULT '',
                seq INTEGER NOT NULL DEFAULT 0,
                UNIQUE(device, time)
            );
            CREATE INDEX IF NOT EXISTS idx_fixes_seq ON fixes(seq);
            CREATE TABLE IF NOT EXISTS anchors (
                id TEXT PRIMARY KEY,
                json TEXT NOT NULL,
                seq INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS plate_events (
                uid TEXT PRIMARY KEY,
                kind TEXT NOT NULL DEFAULT '',
                time_ms INTEGER NOT NULL DEFAULT 0,
                json TEXT NOT NULL,
                seq INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS idx_pe_seq ON plate_events(seq);
            CREATE TABLE IF NOT EXISTS node_detections (
                uid TEXT PRIMARY KEY,
                node TEXT NOT NULL,
                kind TEXT NOT NULL,
                mac TEXT NOT NULL DEFAULT '',
                ssid TEXT NOT NULL DEFAULT '',
                rssi INTEGER NOT NULL DEFAULT 0,
                ch INTEGER NOT NULL DEFAULT 0,
                detail TEXT NOT NULL DEFAULT '',
                time_ms INTEGER NOT NULL DEFAULT 0,
                lat REAL,
                lon REAL,
                acc REAL,
                loc_source TEXT NOT NULL DEFAULT '',
                stored INTEGER NOT NULL DEFAULT 0,
                device TEXT NOT NULL DEFAULT '',
                seq INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS device_positions (
                device TEXT PRIMARY KEY,
                kind TEXT NOT NULL DEFAULT '',
                lat REAL NOT NULL,
                lon REAL NOT NULL,
                acc REAL NOT NULL DEFAULT 0,
                time TEXT NOT NULL,
                source TEXT NOT NULL DEFAULT '',
                place TEXT NOT NULL DEFAULT '',
                beacons INTEGER NOT NULL DEFAULT 0,
                last_seen_ms INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS hub_devices (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                kind TEXT NOT NULL,
                protocol TEXT NOT NULL,
                scopes_json TEXT NOT NULL,
                auth_json TEXT NOT NULL,
                created_at TEXT NOT NULL,
                last_seen TEXT,
                last_ip TEXT NOT NULL DEFAULT '',
                revoked INTEGER NOT NULL DEFAULT 0,
                replay_win TEXT NOT NULL DEFAULT '0:00000000000000000000000000000000',
                caps_json TEXT NOT NULL DEFAULT '{}',
                caps_time TEXT,
                last_lease TEXT,
                jobs_done INTEGER NOT NULL DEFAULT 0,
                jobs_failed INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS hub_invites (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                kind TEXT NOT NULL,
                protocol TEXT NOT NULL,
                by_device TEXT NOT NULL DEFAULT 'admin',
                scopes_json TEXT NOT NULL,
                secret_sealed TEXT NOT NULL,
                expires_s INTEGER NOT NULL,
                used INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS hub_jobs (
                id TEXT PRIMARY KEY,
                type TEXT NOT NULL,
                job_key TEXT NOT NULL,
                watermark INTEGER NOT NULL,
                created_s INTEGER NOT NULL,
                attempts INTEGER NOT NULL DEFAULT 0,
                lease TEXT NOT NULL DEFAULT '',
                leased_by TEXT NOT NULL DEFAULT '',
                lease_expires_s INTEGER NOT NULL DEFAULT 0,
                lease_watermark INTEGER NOT NULL DEFAULT 0,
                tried_by_json TEXT NOT NULL DEFAULT '[]',
                UNIQUE(type, job_key)
            );
            CREATE TABLE IF NOT EXISTS audit_log (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                ts INTEGER NOT NULL,
                scope TEXT NOT NULL,
                actor TEXT NOT NULL,
                action TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                prev_hash TEXT NOT NULL,
                hash TEXT NOT NULL
            );
            ",
        )?;
        Ok(())
    }

    pub fn kv_get(&self, k: &str) -> Result<Option<String>, DbError> {
        let conn = self.conn.lock().unwrap();
        Ok(conn
            .query_row("SELECT v FROM kv WHERE k = ?1", params![k], |r| r.get(0))
            .optional()?)
    }

    pub fn kv_set(&self, k: &str, v: &str) -> Result<(), DbError> {
        let conn = self.conn.lock().unwrap();
        conn.execute(
            "INSERT INTO kv(k, v) VALUES(?1, ?2) ON CONFLICT(k) DO UPDATE SET v = excluded.v",
            params![k, v],
        )?;
        Ok(())
    }

    fn next_seq_locked(conn: &Connection) -> Result<i64, DbError> {
        let cur: i64 = conn
            .query_row("SELECT v FROM kv WHERE k = 'seq'", [], |r| r.get::<_, String>(0))
            .optional()?
            .and_then(|s| s.parse().ok())
            .unwrap_or(0);
        let next = cur + 1;
        conn.execute(
            "INSERT INTO kv(k, v) VALUES('seq', ?1) ON CONFLICT(k) DO UPDATE SET v = excluded.v",
            params![next.to_string()],
        )?;
        Ok(next)
    }

    pub fn current_seq(&self) -> Result<i64, DbError> {
        Ok(self.kv_get("seq")?.and_then(|s| s.parse().ok()).unwrap_or(0))
    }

    pub fn seal_bytes(&self, aad: &str, plain: &[u8]) -> Result<Vec<u8>, DbError> {
        Ok(beaconfix_crypto::cascade_encrypt(&self.key, plain, aad.as_bytes())?)
    }

    pub fn open_bytes(&self, aad: &str, blob: &[u8]) -> Result<Vec<u8>, DbError> {
        Ok(beaconfix_crypto::cascade_decrypt(&self.key, blob, aad.as_bytes())?.to_vec())
    }

    pub fn append_audit(&self, scope: &str, actor: &str, action: &str, payload: &Value) -> Result<(), DbError> {
        let conn = self.conn.lock().unwrap();
        let prev: String = conn
            .query_row("SELECT hash FROM audit_log ORDER BY id DESC LIMIT 1", [], |r| r.get(0))
            .optional()?
            .unwrap_or_else(|| "GENESIS".to_string());
        let ts = Utc::now().timestamp();
        let pj = serde_json::to_string(payload)?;
        let hash = compute_audit_hash(&prev, ts, scope, actor, action, &pj);
        conn.execute(
            "INSERT INTO audit_log(ts, scope, actor, action, payload_json, prev_hash, hash)
             VALUES(?1, ?2, ?3, ?4, ?5, ?6, ?7)",
            params![ts, scope, actor, action, pj, prev, hash],
        )?;
        Ok(())
    }

    pub fn verify_audit_chain(&self) -> Result<(usize, bool, Option<String>), DbError> {
        let conn = self.conn.lock().unwrap();
        let mut stmt = conn.prepare(
            "SELECT id, ts, scope, actor, action, payload_json, prev_hash, hash FROM audit_log ORDER BY id ASC",
        )?;
        let mut rows = stmt.query([])?;
        let mut expected_prev = "GENESIS".to_string();
        let mut count = 0usize;
        while let Some(r) = rows.next()? {
            let id: i64 = r.get(0)?;
            let ts: i64 = r.get(1)?;
            let scope: String = r.get(2)?;
            let actor: String = r.get(3)?;
            let action: String = r.get(4)?;
            let pj: String = r.get(5)?;
            let prev: String = r.get(6)?;
            let hash: String = r.get(7)?;
            if prev != expected_prev {
                return Ok((count, false, Some(format!("audit row {id}: prev_hash mismatch"))));
            }
            let calc = compute_audit_hash(&prev, ts, &scope, &actor, &action, &pj);
            if calc != hash {
                return Ok((count, false, Some(format!("audit row {id}: hash mismatch"))));
            }
            expected_prev = hash;
            count += 1;
        }
        Ok((count, true, None))
    }

    pub fn with_conn<T, F: FnOnce(&Connection) -> Result<T, DbError>>(&self, f: F) -> Result<T, DbError> {
        let conn = self.conn.lock().unwrap();
        f(&conn)
    }

    pub fn ingest_observations(
        &self,
        device: &str,
        obs: &[ObservationDto],
    ) -> Result<(usize, Vec<(String, i64)>), DbError> {
        let conn = self.conn.lock().unwrap();
        let mut accepted = 0usize;
        let mut jobs = Vec::new();
        for o in obs {
            let bssid = o.bssid.trim().to_ascii_uppercase();
            if bssid.len() != 17 || o.acc <= 0.0 || o.acc > 2000.0 {
                continue;
            }
            let seq = Self::next_seq_locked(&conn)?;
            let changes = conn.execute(
                "INSERT OR IGNORE INTO observations(bssid, device, dbm, lat, lon, acc, time, source, range_m, range_sd, seq)
                 VALUES(?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11)",
                params![bssid, device, o.dbm, o.lat, o.lon, o.acc, o.time, o.source, o.range_m, o.range_sd, seq],
            )?;
            if changes > 0 {
                accepted += 1;
                jobs.push((bssid.clone(), seq));
                conn.execute(
                    "INSERT INTO aps(bssid, ssid, seq) VALUES(?1, ?2, ?3)
                     ON CONFLICT(bssid) DO UPDATE SET
                        ssid = CASE WHEN excluded.ssid != '' THEN excluded.ssid ELSE aps.ssid END,
                        seq = excluded.seq",
                    params![bssid, o.ssid, seq],
                )?;
            }
        }
        Ok((accepted, jobs))
    }

    pub fn ingest_fixes(&self, device: &str, fixes: &[FixDto]) -> Result<usize, DbError> {
        let conn = self.conn.lock().unwrap();
        let mut accepted = 0usize;
        for f in fixes {
            if f.lat == 0.0 && f.lon == 0.0 {
                continue;
            }
            let seq = Self::next_seq_locked(&conn)?;
            let ch = conn.execute(
                "INSERT OR IGNORE INTO fixes(device, lat, lon, acc, time, source, provider, place, seq)
                 VALUES(?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9)",
                params![device, f.lat, f.lon, f.acc, f.time, f.source, f.provider, f.place, seq],
            )?;
            if ch > 0 {
                accepted += 1;
            }
        }
        Ok(accepted)
    }

    pub fn ingest_anchors(&self, anchors: &[Value]) -> Result<usize, DbError> {
        let conn = self.conn.lock().unwrap();
        let mut accepted = 0usize;
        for a in anchors {
            let Some(id) = a.get("id").and_then(|v| v.as_str()) else {
                continue;
            };
            let seq = Self::next_seq_locked(&conn)?;
            let raw = serde_json::to_string(a)?;
            conn.execute(
                "INSERT INTO anchors(id, json, seq) VALUES(?1, ?2, ?3)
                 ON CONFLICT(id) DO UPDATE SET json = excluded.json, seq = excluded.seq",
                params![id, raw, seq],
            )?;
            accepted += 1;
        }
        Ok(accepted)
    }

    pub fn ingest_plate_events(&self, events: &[Value]) -> Result<usize, DbError> {
        let conn = self.conn.lock().unwrap();
        let mut accepted = 0usize;
        for ev in events {
            let Some(uid) = ev.get("uid").and_then(|v| v.as_str()) else {
                continue;
            };
            let kind = ev.get("kind").and_then(|v| v.as_str()).unwrap_or("");
            let time_ms = ev.get("timeMs").or_else(|| ev.get("time_ms")).and_then(|v| v.as_i64()).unwrap_or(0);
            let seq = Self::next_seq_locked(&conn)?;
            let raw = serde_json::to_string(ev)?;
            conn.execute(
                "INSERT INTO plate_events(uid, kind, time_ms, json, seq) VALUES(?1, ?2, ?3, ?4, ?5)
                 ON CONFLICT(uid) DO UPDATE SET json = excluded.json, seq = excluded.seq",
                params![uid, kind, time_ms, raw, seq],
            )?;
            accepted += 1;
        }
        Ok(accepted)
    }

    pub fn ingest_node_detections(&self, device: &str, rows: &[NodeDetectionDto]) -> Result<usize, DbError> {
        let conn = self.conn.lock().unwrap();
        let mut accepted = 0usize;
        for r in rows {
            let seq = Self::next_seq_locked(&conn)?;
            let ch = conn.execute(
                "INSERT OR IGNORE INTO node_detections(uid, node, kind, mac, ssid, rssi, ch, detail, time_ms, lat, lon, acc, loc_source, stored, device, seq)
                 VALUES(?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12, ?13, ?14, ?15, ?16)",
                params![
                    r.uid, r.node, r.kind, r.mac, r.ssid, r.rssi, r.ch, r.detail,
                    r.time_ms, r.lat, r.lon, r.acc, r.loc_source, r.stored as i32, device, seq
                ],
            )?;
            if ch > 0 {
                accepted += 1;
            }
        }
        Ok(accepted)
    }

    pub fn set_device_position(&self, device: &str, kind: &str, body: &DevicePositionBody) -> Result<(), DbError> {
        let conn = self.conn.lock().unwrap();
        let now_ms = Utc::now().timestamp_millis();
        conn.execute(
            "INSERT INTO device_positions(device, kind, lat, lon, acc, time, source, place, beacons, last_seen_ms)
             VALUES(?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10)
             ON CONFLICT(device) DO UPDATE SET
                kind = excluded.kind, lat = excluded.lat, lon = excluded.lon, acc = excluded.acc,
                time = excluded.time, source = excluded.source, place = excluded.place,
                beacons = excluded.beacons, last_seen_ms = excluded.last_seen_ms",
            params![device, kind, body.lat, body.lon, body.acc, body.time, body.source, body.place, body.beacons, now_ms],
        )?;
        Ok(())
    }

    pub fn list_device_positions(&self) -> Result<Vec<Value>, DbError> {
        let conn = self.conn.lock().unwrap();
        let now_ms = Utc::now().timestamp_millis();
        let mut stmt = conn.prepare(
            "SELECT device, kind, lat, lon, acc, time, source, place, beacons, last_seen_ms FROM device_positions",
        )?;
        let rows = stmt.query_map([], |r| {
            let last_ms: i64 = r.get(9)?;
            let age_s = ((now_ms - last_ms).max(0) as f64) / 1000.0;
            Ok(json!({
                "device": r.get::<_, String>(0)?,
                "kind": r.get::<_, String>(1)?,
                "lat": r.get::<_, f64>(2)?,
                "lon": r.get::<_, f64>(3)?,
                "acc": r.get::<_, f64>(4)?,
                "time": r.get::<_, String>(5)?,
                "source": r.get::<_, String>(6)?,
                "place": r.get::<_, String>(7)?,
                "beacons": r.get::<_, i32>(8)?,
                "ageS": age_s,
                "online": age_s < 600.0,
            }))
        })?;
        Ok(rows.filter_map(Result::ok).collect())
    }

    pub fn route_heatmap(&self, limit: usize) -> Result<Vec<RoutePointDto>, DbError> {
        let conn = self.conn.lock().unwrap();
        let mut stmt = conn.prepare(
            "SELECT lat, lon, time, acc, source FROM fixes ORDER BY time DESC LIMIT ?1",
        )?;
        let rows = stmt.query_map(params![limit.min(50_000) as i64], |r| {
            Ok(RoutePointDto {
                lat: r.get(0)?,
                lon: r.get(1)?,
                time: r.get(2)?,
                acc: r.get(3)?,
                source: r.get(4)?,
            })
        })?;
        let mut out: Vec<RoutePointDto> = rows.filter_map(Result::ok).collect();
        out.reverse();
        Ok(out)
    }

    pub fn changes_since(&self, since: i64, limit: usize) -> Result<Value, DbError> {
        let conn = self.conn.lock().unwrap();
        let cap = limit.clamp(1, 2000) as i64;
        let mut max_seq = since;

        let mut aps = Vec::new();
        {
            let mut stmt = conn.prepare(
                "SELECT bssid, ssid, freq, lat, lon, acc, source, home, travelling, security, fit_json, seq
                 FROM aps WHERE seq > ?1 ORDER BY seq ASC LIMIT ?2",
            )?;
            let mut rows = stmt.query(params![since, cap])?;
            while let Some(r) = rows.next()? {
                let seq: i64 = r.get(11)?;
                max_seq = max_seq.max(seq);
                let fit: Option<Value> = r.get::<_, Option<String>>(10)?.and_then(|s| serde_json::from_str(&s).ok());
                aps.push(json!({
                    "bssid": r.get::<_, String>(0)?,
                    "ssid": r.get::<_, String>(1)?,
                    "freq": r.get::<_, i32>(2)?,
                    "lat": r.get::<_, Option<f64>>(3)?,
                    "lon": r.get::<_, Option<f64>>(4)?,
                    "acc": r.get::<_, Option<f64>>(5)?,
                    "source": r.get::<_, String>(6)?,
                    "home": r.get::<_, i32>(7)? != 0,
                    "travelling": r.get::<_, i32>(8)? != 0,
                    "security": r.get::<_, String>(9)?,
                    "fit": fit,
                }));
            }
        }

        let mut observations = Vec::new();
        {
            let mut stmt = conn.prepare(
                "SELECT bssid, device, dbm, lat, lon, acc, time, source, range_m, range_sd, seq
                 FROM observations WHERE seq > ?1 ORDER BY seq ASC LIMIT ?2",
            )?;
            let mut rows = stmt.query(params![since, cap])?;
            while let Some(r) = rows.next()? {
                let seq: i64 = r.get(10)?;
                max_seq = max_seq.max(seq);
                observations.push(json!({
                    "bssid": r.get::<_, String>(0)?,
                    "device": r.get::<_, String>(1)?,
                    "dbm": r.get::<_, i32>(2)?,
                    "lat": r.get::<_, f64>(3)?,
                    "lon": r.get::<_, f64>(4)?,
                    "acc": r.get::<_, f64>(5)?,
                    "time": r.get::<_, String>(6)?,
                    "source": r.get::<_, String>(7)?,
                    "rangeM": r.get::<_, Option<f64>>(8)?,
                    "rangeSd": r.get::<_, Option<f64>>(9)?,
                }));
            }
        }

        let mut anchors = Vec::new();
        {
            let mut stmt = conn.prepare("SELECT json, seq FROM anchors WHERE seq > ?1 ORDER BY seq ASC LIMIT ?2")?;
            let mut rows = stmt.query(params![since, cap])?;
            while let Some(r) = rows.next()? {
                let seq: i64 = r.get(1)?;
                max_seq = max_seq.max(seq);
                if let Ok(v) = serde_json::from_str::<Value>(&r.get::<_, String>(0)?) {
                    anchors.push(v);
                }
            }
        }

        let mut plate_events = Vec::new();
        {
            let mut stmt = conn.prepare("SELECT json, seq FROM plate_events WHERE seq > ?1 ORDER BY seq ASC LIMIT ?2")?;
            let mut rows = stmt.query(params![since, cap])?;
            while let Some(r) = rows.next()? {
                let seq: i64 = r.get(1)?;
                max_seq = max_seq.max(seq);
                if let Ok(v) = serde_json::from_str::<Value>(&r.get::<_, String>(0)?) {
                    plate_events.push(v);
                }
            }
        }

        let more = aps.len() as i64 >= cap || observations.len() as i64 >= cap;
        Ok(json!({
            "cursor": max_seq.to_string(),
            "more": more,
            "aps": aps,
            "observations": observations,
            "anchors": anchors,
            "plateEvents": plate_events,
        }))
    }

    pub fn stats(&self) -> Result<Value, DbError> {
        let conn = self.conn.lock().unwrap();
        let cnt = |tbl: &str| -> i64 {
            conn.query_row(&format!("SELECT COUNT(*) FROM {tbl}"), [], |r| r.get(0)).unwrap_or(0)
        };
        Ok(json!({
            "aps": cnt("aps"),
            "observations": cnt("observations"),
            "fixes": cnt("fixes"),
            "anchors": cnt("anchors"),
            "plateEvents": cnt("plate_events"),
            "nodeDetections": cnt("node_detections"),
            "devices": cnt("hub_devices"),
            "jobs": cnt("hub_jobs"),
        }))
    }
}

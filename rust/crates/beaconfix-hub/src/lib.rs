use std::collections::HashMap;
use std::convert::Infallible;
use std::net::SocketAddr;
use std::sync::Arc;
use std::time::Duration;

use axum::{
    body::Bytes,
    extract::{ConnectInfo, OriginalUri, Path, State},
    http::{Extensions, HeaderMap, HeaderValue, Method, StatusCode},
    response::{
        sse::{Event, KeepAlive, Sse},
        IntoResponse, Response,
    },
    routing::{any, get, post},
    Json, Router,
};
use base64::{engine::general_purpose::URL_SAFE_NO_PAD, Engine as _};
use chrono::Utc;
use serde_json::{json, Value};
use subtle::ConstantTimeEq;
use tokio_stream::StreamExt;
use tower_http::cors::{Any, CorsLayer};

use beaconfix_core::{
    hub::{DeviceAuth, HubEngine, Session},
    models::InviteCreateRequest,
};
use beaconfix_crypto::{bfs3, bfs4};

#[derive(Clone)]
pub struct HubAppState {
    pub engine: Arc<HubEngine>,
    pub admin_token: Arc<String>,
    pub trust_proxy: bool,
}

pub fn build_public_router(state: HubAppState) -> Router {
    let cors = CorsLayer::new()
        .allow_origin(Any)
        .allow_methods(Any)
        .allow_headers(Any);
    Router::new()
        .route("/healthz", get(handle_healthz))
        .route("/api/v4/enroll", post(handle_enroll_v4))
        .route("/api/v3/enroll", post(handle_enroll_v3))
        .route("/api/v4/stream", get(handle_stream_v4))
        .route("/api/v3/stream", get(handle_stream_v3))
        .route("/api/v4/{*path}", any(handle_bfs4))
        .route("/api/v3/{*path}", any(handle_bfs3))
        .fallback(|| async { (StatusCode::NOT_FOUND, Json(json!({"error": "not found"}))) })
        .layer(cors)
        .with_state(state)
}

pub fn build_admin_router(state: HubAppState) -> Router {
    Router::new()
        .route("/admin/status", get(admin_status))
        .route("/admin/devices", get(admin_devices))
        .route("/admin/invites", post(admin_create_invite))
        .route("/admin/revoke/{id}", post(admin_revoke))
        .route("/admin/audit/verify", get(admin_audit_verify))
        .with_state(state)
}

fn client_ip(state: &HubAppState, headers: &HeaderMap, ext: &Extensions) -> String {
    if state.trust_proxy {
        if let Some(cf) = headers.get("cf-connecting-ip").and_then(|v| v.to_str().ok()) {
            let s = cf.trim();
            if !s.is_empty() {
                return s.to_string();
            }
        }
        if let Some(xr) = headers.get("x-real-ip").and_then(|v| v.to_str().ok()) {
            let s = xr.trim();
            if !s.is_empty() {
                return s.to_string();
            }
        }
    }
    ext.get::<ConnectInfo<SocketAddr>>()
        .map(|a| a.0.ip().to_string())
        .unwrap_or_else(|| "unknown".into())
}

fn parse_query(uri: &OriginalUri) -> HashMap<String, String> {
    let mut out = HashMap::new();
    let Some(q) = uri.0.query() else {
        return out;
    };
    for pair in q.split('&') {
        if pair.is_empty() {
            continue;
        }
        let (k, v) = pair.split_once('=').unwrap_or((pair, ""));
        out.insert(k.to_string(), v.to_string());
    }
    out
}

fn target_of(uri: &OriginalUri) -> String {
    uri.0
        .path_and_query()
        .map(|pq| pq.as_str().to_string())
        .unwrap_or_else(|| uri.0.path().to_string())
}

fn add_time_header(resp: &mut Response) {
    let ts = Utc::now().timestamp().to_string();
    if let Ok(v) = HeaderValue::from_str(&ts) {
        resp.headers_mut().insert(bfs4::H_SERVER_TIME, v);
    }
}

fn plain_err(status: StatusCode, msg: &str) -> Response {
    let mut r = (status, Json(json!({"error": msg}))).into_response();
    add_time_header(&mut r);
    r
}

async fn handle_healthz() -> Response {
    let mut r = Json(json!({
        "ok": true,
        "api": "bfs4",
        "compat": ["bfs3"],
        "vpnRequired": false,
        "pq": "ML-KEM-1024+X25519 / ML-DSA-87+Ed25519 / XChaCha20-Poly1305+AES-256-GCM",
    }))
    .into_response();
    add_time_header(&mut r);
    r
}

async fn handle_enroll_v4(
    State(state): State<HubAppState>,
    headers: HeaderMap,
    ext: Extensions,
    body: Bytes,
) -> Response {
    let ip = client_ip(&state, &headers, &ext);
    if state.engine.is_blocked(&ip) {
        return plain_err(StatusCode::TOO_MANY_REQUESTS, "rate limited");
    }
    let Ok(req) = serde_json::from_slice::<bfs4::EnrollRequestV4>(&body) else {
        state.engine.note_failure(&ip);
        return plain_err(StatusCode::FORBIDDEN, "enrolment refused");
    };
    match state.engine.enroll_bfs4(&req, &ip) {
        Ok(resp) => {
            let mut r = (StatusCode::OK, Json(resp)).into_response();
            add_time_header(&mut r);
            r
        }
        Err(_) => plain_err(StatusCode::FORBIDDEN, "enrolment refused"),
    }
}

async fn handle_enroll_v3(
    State(state): State<HubAppState>,
    headers: HeaderMap,
    ext: Extensions,
    body: Bytes,
) -> Response {
    let ip = client_ip(&state, &headers, &ext);
    if state.engine.is_blocked(&ip) {
        return plain_err(StatusCode::TOO_MANY_REQUESTS, "rate limited");
    }
    let Ok(val) = serde_json::from_slice::<Value>(&body) else {
        state.engine.note_failure(&ip);
        return plain_err(StatusCode::FORBIDDEN, "enrolment refused");
    };
    match state.engine.enroll_bfs3(&val, &ip) {
        Ok(resp) => {
            let mut r = (StatusCode::OK, Json(resp)).into_response();
            add_time_header(&mut r);
            r
        }
        Err(_) => plain_err(StatusCode::FORBIDDEN, "enrolment refused"),
    }
}

fn read_sealed_bytes(body: &Bytes, headers: &HeaderMap, seal_hdr: &str) -> Option<Vec<u8>> {
    if !body.is_empty() {
        return Some(body.to_vec());
    }
    let hdr = headers.get(seal_hdr)?.to_str().ok()?;
    URL_SAFE_NO_PAD.decode(hdr.trim().trim_end_matches('=')).ok()
}

fn seal_bfs4_http(s: &Session, status: u16, json_val: &Value) -> Response {
    let DeviceAuth::Bfs4 { ref root_key } = s.auth else {
        return plain_err(StatusCode::INTERNAL_SERVER_ERROR, "protocol mismatch");
    };
    let pt = serde_json::to_vec(json_val).unwrap_or_else(|_| b"{}".to_vec());
    let Ok(sealed) = bfs4::seal_response(root_key, &s.device_id, s.counter, status, &pt) else {
        return plain_err(StatusCode::INTERNAL_SERVER_ERROR, "seal failed");
    };
    let mut resp = Response::builder()
        .status(status)
        .header("content-type", bfs4::SEALED_TYPE)
        .header(bfs4::H_COUNTER, s.counter.to_string())
        .header("x-bf-type", "application/json; charset=utf-8")
        .body(axum::body::Body::from(sealed))
        .unwrap_or_else(|_| StatusCode::INTERNAL_SERVER_ERROR.into_response());
    add_time_header(&mut resp);
    resp
}

fn seal_bfs3_http(s: &Session, status: u16, json_val: &Value) -> Response {
    let DeviceAuth::Bfs3 { ref root_key } = s.auth else {
        return plain_err(StatusCode::INTERNAL_SERVER_ERROR, "protocol mismatch");
    };
    let pt = serde_json::to_vec(json_val).unwrap_or_else(|_| b"{}".to_vec());
    let nonce = bfs3::random_bytes::<12>();
    let Ok(sealed) = bfs3::seal_response(root_key, &s.device_id, s.counter, status, &nonce, &pt) else {
        return plain_err(StatusCode::INTERNAL_SERVER_ERROR, "seal failed");
    };
    let mut resp = Response::builder()
        .status(status)
        .header("content-type", bfs3::SEALED_TYPE)
        .header(bfs3::H_COUNTER, s.counter.to_string())
        .header(bfs3::H_NONCE, bfs3::b64u(&nonce))
        .header("x-bf-type", "application/json; charset=utf-8")
        .body(axum::body::Body::from(sealed))
        .unwrap_or_else(|_| StatusCode::INTERNAL_SERVER_ERROR.into_response());
    add_time_header(&mut resp);
    resp
}

async fn handle_bfs4(
    State(state): State<HubAppState>,
    Path(route): Path<String>,
    method: Method,
    uri: OriginalUri,
    headers: HeaderMap,
    ext: Extensions,
    body: Bytes,
) -> Response {
    let ip = client_ip(&state, &headers, &ext);
    if state.engine.is_blocked(&ip) {
        return plain_err(StatusCode::TOO_MANY_REQUESTS, "rate limited");
    }
    let Some(dev_id) = headers.get(bfs4::H_DEVICE).and_then(|v| v.to_str().ok()) else {
        state.engine.note_failure(&ip);
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(counter) = headers
        .get(bfs4::H_COUNTER)
        .and_then(|v| v.to_str().ok())
        .and_then(|s| s.parse::<u64>().ok())
    else {
        state.engine.note_failure(&ip);
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(ts) = headers
        .get(bfs4::H_TIME)
        .and_then(|v| v.to_str().ok())
        .and_then(|s| s.parse::<i64>().ok())
    else {
        state.engine.note_failure(&ip);
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(sealed) = read_sealed_bytes(&body, &headers, bfs4::H_SEALED) else {
        state.engine.note_failure(&ip);
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let target = target_of(&uri);
    let Ok((session, plain)) = state
        .engine
        .open_bfs4_request(method.as_str(), &target, dev_id, counter, ts, &sealed, &ip)
    else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let query = parse_query(&uri);
    let (status, val) = state.engine.dispatch(&session, method.as_str(), &route, &query, &plain);
    seal_bfs4_http(&session, status, &val)
}

async fn handle_bfs3(
    State(state): State<HubAppState>,
    Path(route): Path<String>,
    method: Method,
    uri: OriginalUri,
    headers: HeaderMap,
    ext: Extensions,
    body: Bytes,
) -> Response {
    let ip = client_ip(&state, &headers, &ext);
    if state.engine.is_blocked(&ip) {
        return plain_err(StatusCode::TOO_MANY_REQUESTS, "rate limited");
    }
    let Some(dev_id) = headers.get(bfs3::H_DEVICE).and_then(|v| v.to_str().ok()) else {
        state.engine.note_failure(&ip);
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(counter) = headers
        .get(bfs3::H_COUNTER)
        .and_then(|v| v.to_str().ok())
        .and_then(|s| s.parse::<u64>().ok())
    else {
        state.engine.note_failure(&ip);
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(ts) = headers
        .get(bfs3::H_TIME)
        .and_then(|v| v.to_str().ok())
        .and_then(|s| s.parse::<i64>().ok())
    else {
        state.engine.note_failure(&ip);
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(nonce_b64) = headers.get(bfs3::H_NONCE).and_then(|v| v.to_str().ok()) else {
        state.engine.note_failure(&ip);
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(sealed) = read_sealed_bytes(&body, &headers, bfs3::H_SEALED) else {
        state.engine.note_failure(&ip);
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let target = target_of(&uri);
    let Ok((session, plain)) = state.engine.open_bfs3_request(
        method.as_str(),
        &target,
        dev_id,
        counter,
        ts,
        nonce_b64,
        &sealed,
        &ip,
    ) else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let query = parse_query(&uri);
    let (status, val) = state.engine.dispatch(&session, method.as_str(), &route, &query, &plain);
    seal_bfs3_http(&session, status, &val)
}

async fn handle_stream_v4(
    State(state): State<HubAppState>,
    uri: OriginalUri,
    headers: HeaderMap,
    ext: Extensions,
) -> Response {
    let ip = client_ip(&state, &headers, &ext);
    let Some(dev_id) = headers.get(bfs4::H_DEVICE).and_then(|v| v.to_str().ok()) else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(counter) = headers
        .get(bfs4::H_COUNTER)
        .and_then(|v| v.to_str().ok())
        .and_then(|s| s.parse::<u64>().ok())
    else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(ts) = headers
        .get(bfs4::H_TIME)
        .and_then(|v| v.to_str().ok())
        .and_then(|s| s.parse::<i64>().ok())
    else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(sealed) = read_sealed_bytes(&Bytes::new(), &headers, bfs4::H_SEALED) else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let target = target_of(&uri);
    let Ok((session, _)) =
        state
            .engine
            .open_bfs4_request("GET", &target, dev_id, counter, ts, &sealed, &ip)
    else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let rx = state.engine.subscribe_events();
    let DeviceAuth::Bfs4 { root_key } = session.auth else {
        return plain_err(StatusCode::INTERNAL_SERVER_ERROR, "mismatch");
    };
    let mut seq = 0u64;
    let dev = session.device_id.clone();
    let stream =
        tokio_stream::wrappers::BroadcastStream::new(rx).filter_map(move |msg| {
            let Ok(v) = msg else { return None };
            seq += 1;
            let env = json!({
                "type": v.get("type").cloned().unwrap_or_else(|| json!("fix")),
                "seq": seq,
                "data": v.get("data").cloned().unwrap_or_else(|| json!({})),
            });
            let bytes = serde_json::to_vec(&env).ok()?;
            let line = bfs4::seal_event(&root_key, &dev, counter, seq, &bytes).ok()?;
            Some(Ok::<Event, Infallible>(Event::default().data(line)))
        });
    let mut resp = Sse::new(stream)
        .keep_alive(KeepAlive::new().interval(Duration::from_secs(25)).text("ping"))
        .into_response();
    if let Ok(v) = HeaderValue::from_str(&counter.to_string()) {
        resp.headers_mut().insert(bfs4::H_COUNTER, v);
    }
    add_time_header(&mut resp);
    resp
}

async fn handle_stream_v3(
    State(state): State<HubAppState>,
    uri: OriginalUri,
    headers: HeaderMap,
    ext: Extensions,
) -> Response {
    let ip = client_ip(&state, &headers, &ext);
    let Some(dev_id) = headers.get(bfs3::H_DEVICE).and_then(|v| v.to_str().ok()) else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(counter) = headers
        .get(bfs3::H_COUNTER)
        .and_then(|v| v.to_str().ok())
        .and_then(|s| s.parse::<u64>().ok())
    else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(ts) = headers
        .get(bfs3::H_TIME)
        .and_then(|v| v.to_str().ok())
        .and_then(|s| s.parse::<i64>().ok())
    else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(nonce_b64) = headers.get(bfs3::H_NONCE).and_then(|v| v.to_str().ok()) else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let Some(sealed) = read_sealed_bytes(&Bytes::new(), &headers, bfs3::H_SEALED) else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let target = target_of(&uri);
    let Ok((session, _)) = state
        .engine
        .open_bfs3_request("GET", &target, dev_id, counter, ts, nonce_b64, &sealed, &ip)
    else {
        return plain_err(StatusCode::UNAUTHORIZED, "unauthorized");
    };
    let rx = state.engine.subscribe_events();
    let DeviceAuth::Bfs3 { root_key } = session.auth else {
        return plain_err(StatusCode::INTERNAL_SERVER_ERROR, "mismatch");
    };
    let mut seq = 0u64;
    let dev = session.device_id.clone();
    let stream =
        tokio_stream::wrappers::BroadcastStream::new(rx).filter_map(move |msg| {
            let Ok(v) = msg else { return None };
            seq += 1;
            let env = json!({
                "type": v.get("type").cloned().unwrap_or_else(|| json!("fix")),
                "seq": seq,
                "data": v.get("data").cloned().unwrap_or_else(|| json!({})),
            });
            let bytes = serde_json::to_vec(&env).ok()?;
            let nonce = bfs3::random_bytes::<12>();
            let line = bfs3::seal_event(&root_key, &dev, counter, seq, &nonce, &bytes).ok()?;
            Some(Ok::<Event, Infallible>(Event::default().data(line)))
        });
    let mut resp = Sse::new(stream)
        .keep_alive(KeepAlive::new().interval(Duration::from_secs(25)).text("ping"))
        .into_response();
    if let Ok(v) = HeaderValue::from_str(&counter.to_string()) {
        resp.headers_mut().insert(bfs3::H_COUNTER, v);
    }
    add_time_header(&mut resp);
    resp
}

fn check_admin(state: &HubAppState, headers: &HeaderMap) -> bool {
    let Some(auth) = headers.get("authorization").and_then(|v| v.to_str().ok()) else {
        return false;
    };
    let Some(tok) = auth.strip_prefix("Bearer ") else {
        return false;
    };
    tok.trim().as_bytes().ct_eq(state.admin_token.as_bytes()).into()
}

async fn admin_status(State(state): State<HubAppState>, headers: HeaderMap) -> Response {
    if !check_admin(&state, &headers) {
        return (StatusCode::UNAUTHORIZED, Json(json!({"error": "unauthorized"}))).into_response();
    }
    match state.engine.status_json() {
        Ok(v) => Json(v).into_response(),
        Err(e) => (StatusCode::INTERNAL_SERVER_ERROR, Json(json!({"error": e.to_string()}))).into_response(),
    }
}

async fn admin_devices(State(state): State<HubAppState>, headers: HeaderMap) -> Response {
    if !check_admin(&state, &headers) {
        return (StatusCode::UNAUTHORIZED, Json(json!({"error": "unauthorized"}))).into_response();
    }
    match state.engine.devices_json() {
        Ok(v) => Json(json!({"devices": v})).into_response(),
        Err(e) => (StatusCode::INTERNAL_SERVER_ERROR, Json(json!({"error": e.to_string()}))).into_response(),
    }
}

async fn admin_create_invite(
    State(state): State<HubAppState>,
    headers: HeaderMap,
    Json(req): Json<InviteCreateRequest>,
) -> Response {
    if !check_admin(&state, &headers) {
        return (StatusCode::UNAUTHORIZED, Json(json!({"error": "unauthorized"}))).into_response();
    }
    let scopes = vec!["read".into(), "sync".into(), "control".into()];
    match state
        .engine
        .create_invite(&req.name, &req.kind, &req.protocol, &scopes, req.minutes, "admin")
    {
        Ok(v) => Json(v).into_response(),
        Err(e) => (StatusCode::INTERNAL_SERVER_ERROR, Json(json!({"error": e.to_string()}))).into_response(),
    }
}

async fn admin_revoke(
    State(state): State<HubAppState>,
    Path(id): Path<String>,
    headers: HeaderMap,
) -> Response {
    if !check_admin(&state, &headers) {
        return (StatusCode::UNAUTHORIZED, Json(json!({"error": "unauthorized"}))).into_response();
    }
    match state.engine.revoke(&id) {
        Ok(ok) => Json(json!({"ok": ok})).into_response(),
        Err(e) => (StatusCode::INTERNAL_SERVER_ERROR, Json(json!({"error": e.to_string()}))).into_response(),
    }
}

async fn admin_audit_verify(State(state): State<HubAppState>, headers: HeaderMap) -> Response {
    if !check_admin(&state, &headers) {
        return (StatusCode::UNAUTHORIZED, Json(json!({"error": "unauthorized"}))).into_response();
    }
    match state.engine.db.verify_audit_chain() {
        Ok((count, ok, err)) => Json(json!({"ok": ok, "entries": count, "error": err})).into_response(),
        Err(e) => (StatusCode::INTERNAL_SERVER_ERROR, Json(json!({"error": e.to_string()}))).into_response(),
    }
}

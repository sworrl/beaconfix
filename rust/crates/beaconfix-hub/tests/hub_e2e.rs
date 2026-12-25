use std::sync::Arc;

use beaconfix_core::{db::MasterDb, hub::HubEngine};
use beaconfix_crypto::{bfs3, bfs4, MasterKey512};
use beaconfix_hub::{build_public_router, HubAppState};
use chrono::Utc;
use serde_json::Value;

#[tokio::test]
async fn hub_bfs4_and_bfs3_e2e_round_trip() {
    let db = MasterDb::open_memory(MasterKey512::generate()).unwrap();
    let engine = Arc::new(HubEngine::new(db, "https://hub.test".into(), 600).unwrap());
    let state = HubAppState {
        engine: engine.clone(),
        admin_token: Arc::new("admin-secret".into()),
        trust_proxy: false,
    };

    let app = build_public_router(state);
    let listener = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
    let addr = listener.local_addr().unwrap();
    tokio::spawn(async move {
        axum::serve(listener, app).await.unwrap();
    });

    let base = format!("http://{addr}");
    let cli = reqwest::Client::new();

    // 1. /healthz reports bfs4 + bfs3 compat + vpnRequired: false
    let hz: Value = cli.get(format!("{base}/healthz")).send().await.unwrap().json().await.unwrap();
    assert_eq!(hz["api"], "bfs4");
    assert_eq!(hz["vpnRequired"], false);

    // 2. BFS4 post-quantum enrollment
    let scopes = vec!["read".into(), "sync".into(), "control".into()];
    let inv_obj = engine
        .create_invite("Pixel Test", "android", "bfs4", &scopes, 15, "admin")
        .unwrap();
    let inv = bfs4::InviteV4::parse(inv_obj["invite"].as_str().unwrap()).unwrap();
    let ts = Utc::now().timestamp();
    let en_state = bfs4::client_enroll_init(&inv, "Pixel Test", "android", ts).unwrap();
    let en_resp: bfs4::EnrollResponseV4 = cli
        .post(format!("{base}/api/v4/enroll"))
        .json(&en_state.request)
        .send()
        .await
        .unwrap()
        .json()
        .await
        .unwrap();
    bfs4::client_enroll_verify(&en_state, &en_resp).unwrap();
    let rk = MasterKey512::from_b64u(&en_state.root_key_b64).unwrap();

    // 3. BFS4 sealed GET /api/v4/hello
    let seal_get = bfs4::seal_request(&rk, &en_state.device_id, "GET", "/api/v4/hello", 1, ts, b"").unwrap();
    let r = cli
        .get(format!("{base}/api/v4/hello"))
        .header(bfs4::H_DEVICE, &en_state.device_id)
        .header(bfs4::H_COUNTER, "1")
        .header(bfs4::H_TIME, ts.to_string())
        .header(bfs4::H_SEALED, bfs3::b64u(&seal_get))
        .send()
        .await
        .unwrap();
    assert_eq!(r.status(), 200);
    let body = r.bytes().await.unwrap();
    let hello: Value = serde_json::from_slice(&bfs4::open_response(&rk, &en_state.device_id, 1, 200, &body).unwrap()).unwrap();
    assert_eq!(hello["protocol"], "bfs4");

    // 4. Replay of counter 1 must fail with 401
    let r_replay = cli
        .get(format!("{base}/api/v4/hello"))
        .header(bfs4::H_DEVICE, &en_state.device_id)
        .header(bfs4::H_COUNTER, "1")
        .header(bfs4::H_TIME, ts.to_string())
        .header(bfs4::H_SEALED, bfs3::b64u(&seal_get))
        .send()
        .await
        .unwrap();
    assert_eq!(r_replay.status(), 401);

    // 5. BFS4 sealed POST /api/v4/db/sync + GET /api/v4/routes/heatmap + jobs/lease
    let sync_body = serde_json::json!({
        "device": "Pixel Test",
        "observations": [{
            "bssid": "AA:BB:CC:DD:EE:FF",
            "ssid": "TestNet",
            "dbm": -62,
            "lat": 39.6295,
            "lon": -79.9559,
            "acc": 5.0,
            "time": "2026-12-24T20:00:00",
            "source": "android"
        }],
        "fixes": [{
            "lat": 39.6295,
            "lon": -79.9559,
            "acc": 4.0,
            "time": "2026-12-24T20:00:00",
            "source": "phone-gps"
        }]
    });
    let sync_pt = serde_json::to_vec(&sync_body).unwrap();
    let sync_sealed = bfs4::seal_request(&rk, &en_state.device_id, "POST", "/api/v4/db/sync", 2, ts, &sync_pt).unwrap();
    let r_sync = cli
        .post(format!("{base}/api/v4/db/sync"))
        .header(bfs4::H_DEVICE, &en_state.device_id)
        .header(bfs4::H_COUNTER, "2")
        .header(bfs4::H_TIME, ts.to_string())
        .header("content-type", bfs4::SEALED_TYPE)
        .body(sync_sealed)
        .send()
        .await
        .unwrap();
    assert_eq!(r_sync.status(), 200);
    let sync_ans: Value = serde_json::from_slice(&bfs4::open_response(&rk, &en_state.device_id, 2, 200, &r_sync.bytes().await.unwrap()).unwrap()).unwrap();
    assert_eq!(sync_ans["accepted"]["observations"], 1);
    assert_eq!(sync_ans["accepted"]["fixes"], 1);

    let hm_sealed = bfs4::seal_request(&rk, &en_state.device_id, "GET", "/api/v4/routes/heatmap", 3, ts, b"").unwrap();
    let r_hm = cli
        .get(format!("{base}/api/v4/routes/heatmap"))
        .header(bfs4::H_DEVICE, &en_state.device_id)
        .header(bfs4::H_COUNTER, "3")
        .header(bfs4::H_TIME, ts.to_string())
        .header(bfs4::H_SEALED, bfs3::b64u(&hm_sealed))
        .send()
        .await
        .unwrap();
    assert_eq!(r_hm.status(), 200);
    let hm_ans: Value = serde_json::from_slice(&bfs4::open_response(&rk, &en_state.device_id, 3, 200, &r_hm.bytes().await.unwrap()).unwrap()).unwrap();
    assert_eq!(hm_ans["count"], 1);

    // 6. Legacy BFS3 enrollment + sealed hello compat check
    let inv3_obj = engine
        .create_invite("Legacy Desktop", "desktop", "bfs3", &scopes, 15, "admin")
        .unwrap();
    let inv3 = bfs3::Invite::parse(inv3_obj["invite"].as_str().unwrap()).unwrap();
    let (dsk, dpk) = bfs3::x25519_keygen();
    let spk: [u8; 32] = bfs3::unb64u(&inv3.s).unwrap().try_into().unwrap();
    let sec = bfs3::unb64u(&inv3.k).unwrap();
    let pub_b64 = bfs3::b64u(&dpk);
    let mac = bfs3::enroll_mac(&sec, &inv3.i, "Legacy Desktop", "desktop", &pub_b64, ts);
    let en3_resp: Value = cli
        .post(format!("{base}/api/v3/enroll"))
        .json(&serde_json::json!({
            "inviteId": inv3.i, "name": "Legacy Desktop", "kind": "desktop",
            "pub": pub_b64, "ts": ts, "mac": mac
        }))
        .send()
        .await
        .unwrap()
        .json()
        .await
        .unwrap();
    let rk3 = bfs3::root_key(&bfs3::x25519_shared(&dsk, &spk).unwrap(), &spk, &dpk);
    let dev3 = en3_resp["deviceId"].as_str().unwrap();
    let n3 = bfs3::random_bytes::<12>();
    let seal3 = bfs3::seal_request(&rk3, dev3, "GET", "/api/v3/hello", 1, ts, &n3, b"").unwrap();
    let r3 = cli
        .get(format!("{base}/api/v3/hello"))
        .header(bfs3::H_DEVICE, dev3)
        .header(bfs3::H_COUNTER, "1")
        .header(bfs3::H_TIME, ts.to_string())
        .header(bfs3::H_NONCE, bfs3::b64u(&n3))
        .header(bfs3::H_SEALED, bfs3::b64u(&seal3))
        .send()
        .await
        .unwrap();
    assert_eq!(r3.status(), 200);
    let rn3: [u8; 12] = bfs3::unb64u(r3.headers().get(bfs3::H_NONCE).unwrap().to_str().unwrap()).unwrap().try_into().unwrap();
    let open3: Value = serde_json::from_slice(&bfs3::open_response(&rk3, dev3, 1, 200, &rn3, &r3.bytes().await.unwrap()).unwrap()).unwrap();
    assert_eq!(open3["protocol"], "bfs3");

    // 7. Audit chain integrity check
    let (n, ok, err) = engine.db.verify_audit_chain().unwrap();
    assert!(ok, "audit chain failed: {err:?}");
    assert!(n >= 4);
}

use std::path::PathBuf;

use base64::{engine::general_purpose::URL_SAFE_NO_PAD, Engine as _};
use beaconfix_crypto::{bfs4, MasterKey512};
use chrono::Utc;
use clap::{Parser, Subcommand};
use serde::{Deserialize, Serialize};
use serde_json::{json, Value};

#[derive(Parser)]
#[command(name = "beaconfix-node", version, about = "BeaconFix headless Rust node (BFS4 PQ client)")]
struct Cli {
    #[arg(long, env = "BEACONFIX_NODE_STATE", default_value = "./node-state.json")]
    state: PathBuf,
    #[command(subcommand)]
    cmd: Cmd,
}

#[derive(Subcommand)]
enum Cmd {
    /// Enroll with a BeaconFix Hub using a bfs4: invite string.
    Enroll {
        invite: String,
        #[arg(long, default_value = "rust-node")]
        name: String,
    },
    /// Send a heartbeat and print hub status.
    Heartbeat,
    /// Query hub health and protocol info.
    Ping,
}

#[derive(Serialize, Deserialize)]
struct NodeConfig {
    url: String,
    name: String,
    device_id: String,
    fingerprint: String,
    root_key_b64: String,
    counter: u64,
}

async fn sealed_get(cli: &reqwest::Client, cfg: &mut NodeConfig, route: &str) -> Result<Value, String> {
    cfg.counter += 1;
    let c = cfg.counter;
    let ts = Utc::now().timestamp();
    let rk = MasterKey512::from_b64u(&cfg.root_key_b64).map_err(|e| e.to_string())?;
    let target = format!("/api/v4/{route}");
    let sealed = bfs4::seal_request(&rk, &cfg.device_id, "GET", &target, c, ts, b"")
        .map_err(|e| e.to_string())?;
    let url = format!("{}{}", cfg.url.trim_end_matches('/'), target);
    let resp = cli
        .get(&url)
        .header(bfs4::H_DEVICE, &cfg.device_id)
        .header(bfs4::H_COUNTER, c.to_string())
        .header(bfs4::H_TIME, ts.to_string())
        .header(bfs4::H_SEALED, URL_SAFE_NO_PAD.encode(sealed))
        .send()
        .await
        .map_err(|e| e.to_string())?;
    let status = resp.status().as_u16();
    let bytes = resp.bytes().await.map_err(|e| e.to_string())?;
    let pt = bfs4::open_response(&rk, &cfg.device_id, c, status, &bytes).map_err(|e| e.to_string())?;
    serde_json::from_slice(&pt).map_err(|e| e.to_string())
}

async fn sealed_post(cli: &reqwest::Client, cfg: &mut NodeConfig, route: &str, body: &Value) -> Result<Value, String> {
    cfg.counter += 1;
    let c = cfg.counter;
    let ts = Utc::now().timestamp();
    let rk = MasterKey512::from_b64u(&cfg.root_key_b64).map_err(|e| e.to_string())?;
    let target = format!("/api/v4/{route}");
    let pt = serde_json::to_vec(body).map_err(|e| e.to_string())?;
    let sealed = bfs4::seal_request(&rk, &cfg.device_id, "POST", &target, c, ts, &pt)
        .map_err(|e| e.to_string())?;
    let url = format!("{}{}", cfg.url.trim_end_matches('/'), target);
    let resp = cli
        .post(&url)
        .header(bfs4::H_DEVICE, &cfg.device_id)
        .header(bfs4::H_COUNTER, c.to_string())
        .header(bfs4::H_TIME, ts.to_string())
        .header("content-type", bfs4::SEALED_TYPE)
        .body(sealed)
        .send()
        .await
        .map_err(|e| e.to_string())?;
    let status = resp.status().as_u16();
    let bytes = resp.bytes().await.map_err(|e| e.to_string())?;
    let out = bfs4::open_response(&rk, &cfg.device_id, c, status, &bytes).map_err(|e| e.to_string())?;
    serde_json::from_slice(&out).map_err(|e| e.to_string())
}

#[tokio::main]
async fn main() {
    let cli_args = Cli::parse();
    let http = reqwest::Client::new();

    match cli_args.cmd {
        Cmd::Enroll { invite, name } => {
            let inv = bfs4::InviteV4::parse(&invite).expect("parse bfs4 invite");
            let ts = Utc::now().timestamp();
            let en = bfs4::client_enroll_init(&inv, &name, "node", ts).expect("enroll init");
            let url = format!("{}/api/v4/enroll", inv.u.trim_end_matches('/'));
            let resp: bfs4::EnrollResponseV4 = http
                .post(&url)
                .json(&en.request)
                .send()
                .await
                .expect("send enroll")
                .json()
                .await
                .expect("parse enroll response");
            bfs4::client_enroll_verify(&en, &resp).expect("verify server PQ proof");
            let cfg = NodeConfig {
                url: inv.u,
                name,
                device_id: en.device_id,
                fingerprint: en.fingerprint,
                root_key_b64: en.root_key_b64,
                counter: 0,
            };
            std::fs::write(&cli_args.state, serde_json::to_string_pretty(&cfg).unwrap())
                .expect("write state");
            println!("Enrolled as {} (fp={})", cfg.device_id, cfg.fingerprint);
        }
        Cmd::Heartbeat => {
            let mut cfg: NodeConfig =
                serde_json::from_str(&std::fs::read_to_string(&cli_args.state).expect("read state"))
                    .expect("parse state");
            let cores = std::thread::available_parallelism().map(|n| n.get()).unwrap_or(1);
            let body = json!({
                "capabilities": {
                    "compute": cores,
                    "role": "node",
                    "version": env!("CARGO_PKG_VERSION"),
                    "protocol": "bfs4",
                    "jobs": ["refit"],
                }
            });
            let ans = sealed_post(&http, &mut cfg, "nodes/heartbeat", &body).await.expect("heartbeat");
            std::fs::write(&cli_args.state, serde_json::to_string_pretty(&cfg).unwrap()).expect("save counter");
            println!("{}", serde_json::to_string_pretty(&ans).unwrap());
        }
        Cmd::Ping => {
            let mut cfg: NodeConfig =
                serde_json::from_str(&std::fs::read_to_string(&cli_args.state).expect("read state"))
                    .expect("parse state");
            let ans = sealed_get(&http, &mut cfg, "hello").await.expect("hello");
            std::fs::write(&cli_args.state, serde_json::to_string_pretty(&cfg).unwrap()).expect("save counter");
            println!("{}", serde_json::to_string_pretty(&ans).unwrap());
        }
    }
}

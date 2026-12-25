use std::collections::HashMap;
use std::io::Write;
use std::net::SocketAddr;
use std::path::{Path, PathBuf};
use std::sync::{Arc, Mutex};

use chrono::Utc;
use clap::Parser;
use serde::{Deserialize, Serialize};
use serde_json::{json, Value};
use tokio::net::UdpSocket;

#[derive(Parser)]
#[command(name = "beaconfix-bridge", version, about = "BeaconFix ESP32/LoRa UDP telemetry & command relay")]
struct Cli {
    #[arg(long, default_value_t = 47824)]
    telemetry_port: u16,
    #[arg(long, default_value_t = 47825)]
    cmd_port: u16,
    #[arg(long, default_value = "./bridge_queue.jsonl")]
    queue_file: PathBuf,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
struct PeerEntry {
    name: String,
    addr: SocketAddr,
    last_seen_ms: i64,
}

pub fn enqueue_jsonl(path: &Path, item: &Value) -> std::io::Result<()> {
    if let Some(p) = path.parent() {
        std::fs::create_dir_all(p)?;
    }
    let mut f = std::fs::OpenOptions::new().create(true).append(true).open(path)?;
    writeln!(f, "{}", serde_json::to_string(item).unwrap_or_else(|_| "{}".into()))?;
    Ok(())
}

/// Parse `@NodeName command...` into `(Some("NodeName"), "command...")` or `(None, raw)`.
pub fn parse_command_target(raw: &str) -> (Option<&str>, &str) {
    let trimmed = raw.trim();
    if let Some(rest) = trimmed.strip_prefix('@') {
        if let Some((node, cmd)) = rest.split_once(' ') {
            return (Some(node.trim()), cmd.trim());
        }
    }
    (None, trimmed)
}

#[tokio::main]
async fn main() {
    tracing_subscriber::fmt::init();
    let cli = Cli::parse();

    let peers: Arc<Mutex<HashMap<String, PeerEntry>>> = Arc::new(Mutex::new(HashMap::new()));
    let tel_sock = Arc::new(
        UdpSocket::bind(("0.0.0.0", cli.telemetry_port))
            .await
            .expect("bind telemetry UDP"),
    );
    let cmd_sock = Arc::new(
        UdpSocket::bind(("127.0.0.1", cli.cmd_port))
            .await
            .expect("bind command UDP"),
    );

    tracing::info!(
        "beaconfix-bridge listening telemetry=0.0.0.0:{} cmd=127.0.0.1:{}",
        cli.telemetry_port,
        cli.cmd_port
    );

    let peers_tel = peers.clone();
    let queue_path = cli.queue_file.clone();
    let tel_rx = tel_sock.clone();
    tokio::spawn(async move {
        let mut buf = vec![0u8; 8192];
        loop {
            let Ok((n, src)) = tel_rx.recv_from(&mut buf).await else {
                continue;
            };
            let text = String::from_utf8_lossy(&buf[..n]).to_string();
            let parsed: Value = serde_json::from_str(&text)
                .unwrap_or_else(|_| json!({"raw": text.trim(), "src": src.to_string()}));
            let node_name = parsed
                .get("node")
                .or_else(|| parsed.get("name"))
                .and_then(|v| v.as_str())
                .unwrap_or("unknown")
                .to_string();
            peers_tel.lock().unwrap().insert(
                node_name.clone(),
                PeerEntry {
                    name: node_name,
                    addr: src,
                    last_seen_ms: Utc::now().timestamp_millis(),
                },
            );
            let _ = enqueue_jsonl(
                &queue_path,
                &json!({"ts": Utc::now().timestamp_millis(), "src": src.to_string(), "data": parsed}),
            );
        }
    });

    let mut cmd_buf = vec![0u8; 4096];
    loop {
        let Ok((n, _from)) = cmd_sock.recv_from(&mut cmd_buf).await else {
            continue;
        };
        let raw = String::from_utf8_lossy(&cmd_buf[..n]).to_string();
        let (target, cmd) = parse_command_target(&raw);
        let addrs: Vec<SocketAddr> = {
            let map = peers.lock().unwrap();
            match target {
                Some(name) => map.get(name).map(|p| vec![p.addr]).unwrap_or_default(),
                None => map.values().map(|p| p.addr).collect(),
            }
        };
        let payload = format!("{cmd}\n");
        for addr in addrs {
            let _ = tel_sock.send_to(payload.as_bytes(), addr).await;
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_targeted_and_broadcast_commands() {
        assert_eq!(parse_command_target("@Node1 batt scan"), (Some("Node1"), "batt scan"));
        assert_eq!(parse_command_target("blink"), (None, "blink"));
    }
}

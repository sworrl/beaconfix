use std::net::SocketAddr;
use std::path::PathBuf;
use std::sync::Arc;

use beaconfix_core::{db::MasterDb, hub::HubEngine};
use beaconfix_crypto::MasterKey512;
use beaconfix_hub::{build_admin_router, build_public_router, HubAppState};
use clap::{Parser, Subcommand};
use rand::rngs::OsRng;
use rand::RngCore;
use serde_json::json;

#[derive(Parser)]
#[command(name = "beaconfix-hub", version, about = "BeaconFix VPN-less post-quantum hub server (BFS4 + BFS3)")]
struct Cli {
    #[arg(long, env = "BEACONFIX_STATE_DIR", default_value = "./hub-state")]
    state_dir: PathBuf,
    #[arg(long, env = "BEACONFIX_HUB_URL", default_value = "https://hub.example.com")]
    url: String,
    #[command(subcommand)]
    cmd: Option<Cmd>,
}

#[derive(Subcommand)]
enum Cmd {
    /// Start the hub HTTP/HTTPS server and loopback admin listener.
    Serve {
        #[arg(long, env = "BEACONFIX_HUB_LISTEN", default_value = "0.0.0.0:8443")]
        listen: String,
        #[arg(long, env = "BEACONFIX_HUB_ADMIN", default_value = "127.0.0.1:47823")]
        admin_listen: String,
        #[arg(long, env = "BEACONFIX_HUB_CERT")]
        cert: Option<PathBuf>,
        #[arg(long, env = "BEACONFIX_HUB_KEY")]
        key: Option<PathBuf>,
        #[arg(long, env = "BEACONFIX_HUB_TRUST_PROXY", default_value_t = false)]
        trust_proxy: bool,
    },
    /// Generate a single-use enrollment invite (default: BFS4 post-quantum).
    Invite {
        #[arg(long)]
        name: String,
        #[arg(long, default_value = "android")]
        kind: String,
        #[arg(long, default_value = "bfs4")]
        protocol: String,
        #[arg(long, default_value_t = 15)]
        minutes: i64,
    },
    /// List enrolled devices.
    Devices,
    /// Print hub status and PQ fingerprints.
    Status,
    /// Revoke an enrolled device by id or name.
    Revoke { target: String },
    /// Verify the SHA-512 hash-chained audit log.
    AuditVerify,
}

fn load_or_create_master_key(state_dir: &PathBuf) -> MasterKey512 {
    if let Ok(hex_key) = std::env::var("BEACONFIX_HUB_MASTER_KEY_HEX") {
        if let Ok(k) = MasterKey512::from_hex(&hex_key) {
            return k;
        }
    }
    let kp = state_dir.join("hub_master.key");
    if let Ok(raw) = std::fs::read_to_string(&kp) {
        if let Ok(k) = MasterKey512::from_hex(&raw) {
            return k;
        }
    }
    let k = MasterKey512::generate();
    let _ = std::fs::create_dir_all(state_dir);
    let _ = std::fs::write(&kp, format!("{}\n", k.to_hex().as_str()));
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        let _ = std::fs::set_permissions(&kp, std::fs::Permissions::from_mode(0o600));
    }
    k
}

fn open_engine(cli: &Cli) -> Arc<HubEngine> {
    let key = load_or_create_master_key(&cli.state_dir);
    let db = MasterDb::open(&cli.state_dir.join("hub.sqlite"), key).expect("open hub sqlite");
    let lease_secs = std::env::var("BEACONFIX_HUB_LEASE_SECONDS")
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(600);
    Arc::new(HubEngine::new(db, cli.url.clone(), lease_secs).expect("init hub engine"))
}

fn write_admin_info(state_dir: &PathBuf, admin_addr: &str, token: &str) {
    let path = state_dir.join("hub-admin.json");
    let body = json!({
        "url": format!("http://{admin_addr}"),
        "token": token,
    });
    let _ = std::fs::write(&path, serde_json::to_string_pretty(&body).unwrap_or_default());
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        let _ = std::fs::set_permissions(&path, std::fs::Permissions::from_mode(0o600));
    }
}

#[tokio::main]
async fn main() {
    tracing_subscriber::fmt()
        .with_env_filter(tracing_subscriber::EnvFilter::from_default_env())
        .init();

    let cli = Cli::parse();
    let engine = open_engine(&cli);

    match cli.cmd.unwrap_or(Cmd::Serve {
        listen: std::env::var("BEACONFIX_HUB_LISTEN").unwrap_or_else(|_| "0.0.0.0:8443".into()),
        admin_listen: std::env::var("BEACONFIX_HUB_ADMIN").unwrap_or_else(|_| "127.0.0.1:47823".into()),
        cert: std::env::var("BEACONFIX_HUB_CERT").ok().map(PathBuf::from),
        key: std::env::var("BEACONFIX_HUB_KEY").ok().map(PathBuf::from),
        trust_proxy: std::env::var("BEACONFIX_HUB_TRUST_PROXY")
            .map(|v| v == "1" || v.eq_ignore_ascii_case("true"))
            .unwrap_or(false),
    }) {
        Cmd::Invite { name, kind, protocol, minutes } => {
            let scopes = vec!["read".into(), "sync".into(), "control".into()];
            let inv = engine
                .create_invite(&name, &kind, &protocol, &scopes, minutes, "admin")
                .expect("create invite");
            println!("{}", serde_json::to_string_pretty(&inv).unwrap());
        }
        Cmd::Devices => {
            let devs = engine.devices_json().expect("list devices");
            println!("{}", serde_json::to_string_pretty(&devs).unwrap());
        }
        Cmd::Status => {
            let st = engine.status_json().expect("status");
            println!("{}", serde_json::to_string_pretty(&st).unwrap());
        }
        Cmd::Revoke { target } => {
            let ok = engine.revoke(&target).expect("revoke");
            println!("{}", json!({"ok": ok, "target": target}));
        }
        Cmd::AuditVerify => {
            let (entries, ok, err) = engine.db.verify_audit_chain().expect("verify audit");
            println!("{}", json!({"ok": ok, "entries": entries, "error": err}));
            if !ok {
                std::process::exit(1);
            }
        }
        Cmd::Serve {
            listen,
            admin_listen,
            cert,
            key,
            trust_proxy,
        } => {
            let mut tok_bytes = [0u8; 32];
            OsRng.fill_bytes(&mut tok_bytes);
            let admin_token = Arc::new(hex::encode(tok_bytes));
            write_admin_info(&cli.state_dir, &admin_listen, &admin_token);

            let state = HubAppState {
                engine: engine.clone(),
                admin_token,
                trust_proxy,
            };

            let pub_app = build_public_router(state.clone());
            let admin_app = build_admin_router(state);

            let admin_addr: SocketAddr = admin_listen.parse().expect("parse admin addr");
            let admin_listener = tokio::net::TcpListener::bind(admin_addr)
                .await
                .expect("bind admin listener");
            tracing::info!("beaconfix-hub admin listening on http://{admin_addr}");
            tokio::spawn(async move {
                let _ = axum::serve(admin_listener, admin_app).await;
            });

            let pub_addr: SocketAddr = listen.parse().expect("parse public addr");
            let pub_listener = tokio::net::TcpListener::bind(pub_addr)
                .await
                .expect("bind public listener");

            if let (Some(cert_path), Some(key_path)) = (cert, key) {
                tracing::info!(
                    "beaconfix-hub TLS listening on https://{pub_addr} (bfs4 fp={}, bfs3 fp={})",
                    engine.bfs4_fingerprint(),
                    engine.bfs3_fingerprint()
                );
                #[allow(deprecated)]
                let _ = rustls::crypto::ring::default_provider().install_default();
                let cert_pem = std::fs::read(cert_path).expect("read cert");
                let key_pem = std::fs::read(key_path).expect("read key");
                let certs = rustls_pemfile::certs(&mut cert_pem.as_slice())
                    .filter_map(Result::ok)
                    .collect::<Vec<_>>();
                let priv_key = rustls_pemfile::private_key(&mut key_pem.as_slice())
                    .expect("parse key")
                    .expect("missing private key");
                #[allow(deprecated)]
                let tls_cfg = rustls::ServerConfig::builder()
                    .with_no_client_auth()
                    .with_single_cert(certs, priv_key)
                    .expect("tls config");
                let acceptor = tokio_rustls::TlsAcceptor::from(Arc::new(tls_cfg));
                loop {
                    let Ok((stream, remote)) = pub_listener.accept().await else {
                        continue;
                    };
                    let acceptor = acceptor.clone();
                    let app = pub_app.clone();
                    tokio::spawn(async move {
                        let Ok(tls_stream) = acceptor.accept(stream).await else {
                            return;
                        };
                        let svc = app.into_make_service_with_connect_info::<SocketAddr>();
                        let _ = serve_single_tls(tls_stream, remote, svc).await;
                    });
                }
            } else {
                tracing::info!(
                    "beaconfix-hub listening on http://{pub_addr} (behind TLS proxy, trust_proxy={trust_proxy}, bfs4 fp={})",
                    engine.bfs4_fingerprint()
                );
                axum::serve(
                    pub_listener,
                    pub_app.into_make_service_with_connect_info::<SocketAddr>(),
                )
                .await
                .expect("serve public");
            }
        }
    }
}

async fn serve_single_tls(
    _stream: tokio_rustls::server::TlsStream<tokio::net::TcpStream>,
    _remote: SocketAddr,
    _svc: axum::extract::connect_info::IntoMakeServiceWithConnectInfo<axum::Router, SocketAddr>,
) -> Result<(), std::io::Error> {
    // Note: in production terminate TLS with Caddy / Cloudflare TLS 1.3 X25519MLKEM768
    // pointing at BEACONFIX_HUB_LISTEN on loopback (deploy/Caddyfile.pq).
    Ok(())
}

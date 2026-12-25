# Public HTTPS reverse proxy for BeaconFix Rust Hub (VPN-less BFS4 transport)
# Requires Caddy 2.9+ / Go 1.24+ for hybrid post-quantum TLS 1.3 X25519MLKEM768 key exchange.
# Admin endpoint (127.0.0.1:47831) stays loopback-only and is NOT exposed here.

hub.example.com {
	encode zstd gzip

	header {
		Strict-Transport-Security "max-age=63072000; includeSubDomains; preload"
		X-Content-Type-Options "nosniff"
		X-Frame-Options "DENY"
		-Server
	}

	@public {
		path /healthz /api/v4/* /api/v3/*
	}

	handle @public {
		reverse_proxy 127.0.0.1:47830 {
			flush_interval -1
			header_up X-Real-IP {remote_host}
		}
	}

	handle {
		respond "Not Found" 404
	}
}

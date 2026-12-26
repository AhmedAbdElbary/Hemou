# TLS Certificates Runbook

All external traffic terminates at Caddy (`docker/caddy/Caddyfile`) with TLS 1.2/1.3, modern ciphers, HTTP->HTTPS redirect, and HSTS (`max-age=31536000; includeSubDomains`).

## 1. ACME Mode (Default in Production)
Set in `.env`:
- `HEMOU_PUBLIC_HOSTNAME=hemou.example.com`
- `HEMOU_TLS_MODE=acme`
- `HEMOU_TLS_CERTIFICATE_SOURCE=Acme`
- `HEMOU_ACME_EMAIL=ops@example.com`

Ensure host ports `80` and `443` are reachable for ACME HTTP-01/TLS-ALPN-01 challenges. Caddy runs non-root and listens on `8080`/`8443` inside the container; `docker-compose.prod.yml` maps host `80`/`443` to them, so ACME still sees the standard ports.

## 2. Mounted Certificate Mode
1. Place `tls.crt` (fullchain PEM) and `tls.key` (private key, `chmod 600`) in `HEMOU_MOUNTED_CERTS_DIR` (default `./docker/caddy/certs`).
2. Set in `.env`:
   - `HEMOU_TLS_MODE=mounted`
   - `HEMOU_TLS_CERTIFICATE_SOURCE=Mounted`
3. Reload Caddy: `docker compose -f docker-compose.yml -f docker-compose.prod.yml restart caddy`.

## 3. Expiry Monitoring
Schedule `scripts/ops/cert-expiry-check.sh` via cron/systemd timer to push `hemou_tls_cert_expiry_timestamp_seconds` to Pushgateway (`HemouTlsCertificateExpiringSoon` fires at `< 14d`).

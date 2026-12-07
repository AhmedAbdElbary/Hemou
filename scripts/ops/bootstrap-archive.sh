#!/usr/bin/env bash
set -euo pipefail

# Captures the off-host bootstrap archive consumed by reprovision-vm.sh (HEMOU_BOOTSTRAP_ARCHIVE):
# .env, TLS certs (docker/caddy/certs), and the deployment bundle (Compose files + docker/ config dir).
# Contains secrets: store it encrypted and off-host.

APP_DIR="${HEMOU_APP_DIR:-/opt/hemou}"
OUTPUT="${HEMOU_BOOTSTRAP_ARCHIVE:-./hemou-bootstrap-$(date -u +%Y%m%dT%H%M%SZ).tar.gz}"
BUNDLE=(.env docker-compose.yml docker-compose.prod.yml docker)

for path in "${BUNDLE[@]}"; do
  if [[ ! -e "${APP_DIR}/${path}" ]]; then
    echo "[bootstrap-archive] ERROR: ${APP_DIR}/${path} is missing." >&2
    exit 1
  fi
done

umask 077
tar -czf "${OUTPUT}" -C "${APP_DIR}" "${BUNDLE[@]}"
echo "[bootstrap-archive] Wrote ${OUTPUT} (${BUNDLE[*]}). Copy it off-host."

#!/usr/bin/env bash
set -euo pipefail

# Idempotent single-VM re-provisioning script targeting RTO <= 2 hours.
# Prerequisites: Ubuntu/Debian Linux VM, off-host .env + certs archive, and managed PostgreSQL reachable.

APP_DIR="${HEMOU_APP_DIR:-/opt/hemou}"
BOOTSTRAP_ARCHIVE="${HEMOU_BOOTSTRAP_ARCHIVE:-}"
COMPOSE_FILES="-f docker-compose.yml -f docker-compose.prod.yml"

echo "[reprovision-vm] 1/5 Ensuring Docker Engine & Compose plugin..."
if ! command -v docker >/dev/null 2>&1; then
  curl -fsSL https://get.docker.com | sh
  systemctl enable --now docker
fi

mkdir -p "${APP_DIR}"
cd "${APP_DIR}"

if [[ -n "${BOOTSTRAP_ARCHIVE}" && -f "${BOOTSTRAP_ARCHIVE}" ]]; then
  echo "[reprovision-vm] 2/5 Restoring .env and TLS certs from ${BOOTSTRAP_ARCHIVE}..."
  tar -xzf "${BOOTSTRAP_ARCHIVE}" -C "${APP_DIR}"
  chmod 600 "${APP_DIR}/.env"
else
  echo "[reprovision-vm] 2/5 Skipping bootstrap archive (using existing ${APP_DIR}/.env)."
fi

if [[ ! -f "${APP_DIR}/.env" ]]; then
  echo "[reprovision-vm] ERROR: ${APP_DIR}/.env is missing." >&2
  exit 1
fi

echo "[reprovision-vm] 3/5 Pulling digest-pinned images..."
docker compose ${COMPOSE_FILES} pull

echo "[reprovision-vm] 4/5 Starting production stack..."
docker compose ${COMPOSE_FILES} up -d

echo "[reprovision-vm] 5/5 Waiting for API health..."
for i in $(seq 1 36); do
  if docker exec hemou-api bash -c 'echo > /dev/tcp/127.0.0.1/8080' >/dev/null 2>&1; then
    echo "[reprovision-vm] hemou-api is healthy (attempt ${i})."
    exit 0
  fi
  sleep 5
done

echo "[reprovision-vm] ERROR: hemou-api failed to become healthy within 180s." >&2
exit 1

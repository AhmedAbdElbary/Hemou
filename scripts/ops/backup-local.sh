#!/usr/bin/env bash
set -euo pipefail

BACKUP_ROOT="${HEMOU_BACKUP_TARGET:-./.data/backups}"
RETENTION_DAYS="${HEMOU_BACKUP_RETENTION_DAYS:-14}"
PG_CONTAINER="${HEMOU_PG_CONTAINER:-hemou-pg}"
PG_DB="${HEMOU_PG_DB:-hemou}"
PG_USER="${HEMOU_PG_USER:-hemou}"
BLOB_VOLUME="${HEMOU_BLOB_VOLUME:-hemou_blob_data}"
PUSHGATEWAY_URL="${HEMOU_PUSHGATEWAY_URL:-http://127.0.0.1:9091}"

TS="$(date -u +%Y%m%dT%H%M%SZ)"
DEST_DIR="${BACKUP_ROOT}/${TS}"
mkdir -p "${DEST_DIR}"

push_metrics() {
  local status="$1"
  local now_ts
  now_ts="$(date -u +%s)"
  if command -v curl >/dev/null 2>&1; then
    {
      echo "# TYPE hemou_backup_last_status gauge"
      echo "hemou_backup_last_status ${status}"
      if [[ "${status}" == "1" ]]; then
        echo "# TYPE hemou_backup_last_success_timestamp_seconds gauge"
        echo "hemou_backup_last_success_timestamp_seconds ${now_ts}"
      fi
    } | curl -sS --max-time 5 --data-binary @- "${PUSHGATEWAY_URL}/metrics/job/hemou_backup" >/dev/null 2>&1 || true
  fi
}

trap 'push_metrics 0' ERR

echo "[backup-local] Dumping PostgreSQL database '${PG_DB}' from '${PG_CONTAINER}'..."
docker exec "${PG_CONTAINER}" pg_dump -U "${PG_USER}" -d "${PG_DB}" -Fc > "${DEST_DIR}/hemou.pg.dump"

echo "[backup-local] Archiving blob volume '${BLOB_VOLUME}'..."
docker run --rm -v "${BLOB_VOLUME}:/blobs:ro" -v "$(cd "${DEST_DIR}" && pwd):/out" \
  alpine:3.21 tar -czf /out/blobs.tar.gz -C /blobs .

echo "[backup-local] Writing SHA-256 manifest..."
(
  cd "${DEST_DIR}"
  sha256sum hemou.pg.dump blobs.tar.gz > manifest.sha256
)

echo "[backup-local] Pruning backups older than ${RETENTION_DAYS} days..."
find "${BACKUP_ROOT}" -mindepth 1 -maxdepth 1 -type d -mtime "+${RETENTION_DAYS}" -exec rm -rf {} +

push_metrics 1
echo "[backup-local] Completed: ${DEST_DIR}"

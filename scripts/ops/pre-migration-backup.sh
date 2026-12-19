#!/usr/bin/env bash
set -euo pipefail

# Runs a pre-migration database backup and writes the JSON marker expected by
# Hemou:Database:PreMigrationBackupMarkerPath.

MARKER_PATH="${HEMOU_BACKUP_MARKER_PATH:-./.data/backup-markers/pre-migration-backup.json}"
BACKUP_ROOT="${HEMOU_BACKUP_TARGET:-./.data/backups}"
MODE="${HEMOU_DEPLOYMENT_MODE:-Local}"

mkdir -p "$(dirname "${MARKER_PATH}")"
mkdir -p "${BACKUP_ROOT}"

TS="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
TS_SLUG="$(date -u +%Y%m%dT%H%M%SZ)"
DUMP_PATH="${BACKUP_ROOT}/pre-migration-${TS_SLUG}.pg.dump"

if [[ "${MODE}" == "Production" ]]; then
  : "${HEMOU_PROD_DB_CONNECTION_STRING:?HEMOU_PROD_DB_CONNECTION_STRING is required in Production mode}"
  pg_dump "${HEMOU_PROD_DB_CONNECTION_STRING}" -Fc -f "${DUMP_PATH}"
else
  PG_CONTAINER="${HEMOU_PG_CONTAINER:-hemou-pg}"
  PG_DB="${HEMOU_PG_DB:-hemou}"
  PG_USER="${HEMOU_PG_USER:-hemou}"
  docker exec "${PG_CONTAINER}" pg_dump -U "${PG_USER}" -d "${PG_DB}" -Fc > "${DUMP_PATH}"
fi

SHA256="$(sha256sum "${DUMP_PATH}" | awk '{print $1}')"
printf '{"completedAtUtc":"%s","sha256":"%s","target":"%s"}\n' "${TS}" "${SHA256}" "${DUMP_PATH}" > "${MARKER_PATH}"
echo "[pre-migration-backup] Wrote marker: ${MARKER_PATH}"

#!/usr/bin/env bash
set -euo pipefail

BACKUP_ROOT="${HEMOU_BACKUP_TARGET:-./.data/backups}"
PG_IMAGE="pgvector/pgvector:0.8.0-pg17@sha256:40b404964359299eefdd5f8518facf1886c562848cf4de13b6eaf91cb70c2b87"

LATEST_DIR="$(find "${BACKUP_ROOT}" -mindepth 1 -maxdepth 1 -type d | sort | tail -n 1)"
if [[ -z "${LATEST_DIR}" ]]; then
  echo "[restore-verify] No backup directories found in ${BACKUP_ROOT}" >&2
  exit 1
fi

echo "[restore-verify] Verifying checksums in ${LATEST_DIR}..."
(cd "${LATEST_DIR}" && sha256sum -c manifest.sha256)

VERIFY_CONTAINER="hemou-pg-restore-verify-$$"
BLOB_TMP="${BACKUP_ROOT}/.restore-verify-blobs-$$"
cleanup() {
  docker rm -f "${VERIFY_CONTAINER}" >/dev/null 2>&1 || true
  rm -rf "${BLOB_TMP}"
}
trap cleanup EXIT

echo "[restore-verify] Extracting blobs.tar.gz and verifying contents..."
mkdir -p "${BLOB_TMP}"
tar -xzf "${LATEST_DIR}/blobs.tar.gz" -C "${BLOB_TMP}"
BLOB_COUNT="$(find "${BLOB_TMP}" -type f | wc -l | tr -d ' ')"
if [[ -f "${LATEST_DIR}/blobs.manifest" ]]; then
  EXPECTED_BLOB_COUNT="$(grep -c . "${LATEST_DIR}/blobs.manifest" || true)"
  if [[ "${EXPECTED_BLOB_COUNT}" -gt 0 ]]; then
    BLOB_MANIFEST="$(cd "${LATEST_DIR}" && pwd)/blobs.manifest"
    (cd "${BLOB_TMP}" && sha256sum --quiet -c "${BLOB_MANIFEST}")
  fi
else
  echo "[restore-verify] WARNING: no blobs.manifest (older backup); checking file count against archive listing only." >&2
  EXPECTED_BLOB_COUNT="$(tar -tzf "${LATEST_DIR}/blobs.tar.gz" | grep -vc '/$' || true)"
fi
if [[ "${BLOB_COUNT}" -ne "${EXPECTED_BLOB_COUNT}" ]]; then
  echo "[restore-verify] ERROR: extracted ${BLOB_COUNT} blob files, expected ${EXPECTED_BLOB_COUNT}" >&2
  exit 1
fi
echo "[restore-verify] blobs=${BLOB_COUNT} extracted and verified."

echo "[restore-verify] Starting throwaway pgvector container '${VERIFY_CONTAINER}'..."
docker run -d --name "${VERIFY_CONTAINER}" \
  -e POSTGRES_DB=hemou \
  -e POSTGRES_USER=hemou \
  -e POSTGRES_PASSWORD=verify_only \
  "${PG_IMAGE}" >/dev/null

for _ in $(seq 1 30); do
  if docker exec "${VERIFY_CONTAINER}" pg_isready -U hemou -d hemou >/dev/null 2>&1; then
    break
  fi
  sleep 1
done

echo "[restore-verify] Restoring dump..."
docker exec -i "${VERIFY_CONTAINER}" pg_restore -U hemou -d hemou --clean --if-exists < "${LATEST_DIR}/hemou.pg.dump"

echo "[restore-verify] Running integrity checks..."
SCHEMA_COUNT="$(docker exec "${VERIFY_CONTAINER}" psql -U hemou -d hemou -tAc "SELECT count(*) FROM hemou_meta.schemaversions;")"
DOC_COUNT="$(docker exec "${VERIFY_CONTAINER}" psql -U hemou -d hemou -tAc "SELECT count(*) FROM knowledge.documents;")"
AUDIT_COUNT="$(docker exec "${VERIFY_CONTAINER}" psql -U hemou -d hemou -tAc "SELECT count(*) FROM audit.audit_entries;")"

echo "[restore-verify] schemaversions=${SCHEMA_COUNT}, documents=${DOC_COUNT}, audit_entries=${AUDIT_COUNT}"
if [[ "${SCHEMA_COUNT}" -lt 1 ]]; then
  echo "[restore-verify] ERROR: schemaversions table is empty" >&2
  exit 1
fi

echo "[restore-verify] PASSED."

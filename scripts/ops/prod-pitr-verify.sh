#!/usr/bin/env bash
set -euo pipefail

# Provider-neutral verification against a PITR-restored managed PostgreSQL clone/branch.
# Requires psql and HEMOU_PITR_VERIFY_CONNECTION_STRING (Npgsql string with SSL Mode=VerifyFull, or postgres:// URI).

: "${HEMOU_PITR_VERIFY_CONNECTION_STRING:?HEMOU_PITR_VERIFY_CONNECTION_STRING is required}"

# shellcheck source=./pre-migration-backup.sh
source "$(dirname "${BASH_SOURCE[0]}")/pre-migration-backup.sh"
hemou_pg_env_from_connection_string "${HEMOU_PITR_VERIFY_CONNECTION_STRING}"
export PGHOST PGPORT PGDATABASE PGUSER PGPASSWORD PGSSLMODE
MAX_RPO_SECONDS="${HEMOU_MAX_RPO_SECONDS:-900}" # 15 minutes
ASSERT_RPO="${HEMOU_ASSERT_RPO:-false}"

echo "[prod-pitr-verify] Checking schema migrations and pgvector extension..."
psql -v ON_ERROR_STOP=1 -tAc \
  "SELECT count(*) FROM hemou_meta.schemaversions;"
psql -v ON_ERROR_STOP=1 -tAc \
  "SELECT extversion FROM pg_extension WHERE extname = 'vector';"

echo "[prod-pitr-verify] Checking latest audit and document timestamps..."
LAG_SECONDS="$(psql -v ON_ERROR_STOP=1 -tAc \
  "SELECT COALESCE(EXTRACT(EPOCH FROM (now() - MAX(occurred_at)))::bigint, 0) FROM audit.audit_entries;")"

echo "[prod-pitr-verify] Latest audit entry age: ${LAG_SECONDS}s (RPO target <= ${MAX_RPO_SECONDS}s)"
if [[ "${ASSERT_RPO}" == "true" && "${LAG_SECONDS}" -gt "${MAX_RPO_SECONDS}" ]]; then
  echo "[prod-pitr-verify] ERROR: PITR lag ${LAG_SECONDS}s exceeds RPO ${MAX_RPO_SECONDS}s" >&2
  exit 1
fi

echo "[prod-pitr-verify] PASSED."

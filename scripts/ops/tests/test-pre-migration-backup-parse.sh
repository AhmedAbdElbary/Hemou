#!/usr/bin/env bash
set -euo pipefail

# Smoke test for pre-migration-backup.sh connection-string parsing. Needs no database.

SCRIPT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/pre-migration-backup.sh"
# shellcheck source=../pre-migration-backup.sh
source "${SCRIPT}"

FAILURES=0

expect() {
  local name="$1" expected="$2" actual="$3"
  if [[ "${actual}" != "${expected}" ]]; then
    echo "FAIL [${CASE}] ${name}: expected '${expected}', got '${actual}'" >&2
    FAILURES=$((FAILURES + 1))
  fi
}

check() {
  CASE="$1"
  hemou_pg_env_from_connection_string "$2" 2>/dev/null
  expect PGHOST "$3" "${PGHOST}"
  expect PGPORT "$4" "${PGPORT}"
  expect PGDATABASE "$5" "${PGDATABASE}"
  expect PGUSER "$6" "${PGUSER}"
  expect PGPASSWORD "$7" "${PGPASSWORD}"
  expect PGSSLMODE "$8" "${PGSSLMODE}"
  echo "ok [${CASE}]"
}

check "uri" \
  "postgresql://hemou_app:p%40ss%3Bword@db.example.com:6543/hemou?sslmode=verify-full&application_name=x" \
  "db.example.com" "6543" "hemou" "hemou_app" "p@ss;word" "verify-full"
check "uri-minimal" "postgres://db/hemou" "db" "" "hemou" "" "" ""
check "npgsql" \
  "Host=db;Port=5432;Database=hemou;Username=hemou_app;Password=p@ss;word;SSL Mode=Require" \
  "db" "5432" "hemou" "hemou_app" "p@ss;word" "require"
check "npgsql-aliases" \
  "server = db2 ; initial catalog=hemou;User ID=svc;PWD=secret;sslmode=VerifyFull;Pooling=true" \
  "db2" "" "hemou" "svc" "secret" "verify-full"
check "npgsql-quoted" \
  "Host=db;Database=\"he;mou\";User Id=app;Password=\"a;b=\"\"c\"\"\";SslMode=VerifyCA" \
  "db" "" "he;mou" "app" "a;b=\"c\"" "verify-ca"

PARSE_OUTPUT="$(HEMOU_PROD_DB_CONNECTION_STRING="Host=db;Username=u;Password=topsecret;SSL Mode=Disable" bash "${SCRIPT}" --parse-only)"
CASE="parse-only"
expect "redacted output" "PGHOST=db
PGPORT=
PGDATABASE=
PGUSER=u
PGPASSWORD=<redacted>
PGSSLMODE=disable" "${PARSE_OUTPUT}"
if [[ "${PARSE_OUTPUT}" == *topsecret* ]]; then
  echo "FAIL [parse-only] password leaked in output" >&2
  FAILURES=$((FAILURES + 1))
fi
echo "ok [parse-only]"

if HEMOU_PROD_DB_CONNECTION_STRING="Host=db;SSL Mode=Bogus" bash "${SCRIPT}" --parse-only >/dev/null 2>&1; then
  echo "FAIL [invalid-sslmode] expected non-zero exit" >&2
  FAILURES=$((FAILURES + 1))
fi
echo "ok [invalid-sslmode]"

if (( FAILURES > 0 )); then
  echo "${FAILURES} assertion(s) failed" >&2
  exit 1
fi
echo "All pre-migration-backup parse tests passed."

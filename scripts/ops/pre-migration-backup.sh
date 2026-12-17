#!/usr/bin/env bash

# Runs a pre-migration database backup and writes the JSON marker expected by
# Hemou:Database:PreMigrationBackupMarkerPath.
#
# Production mode reads HEMOU_PROD_DB_CONNECTION_STRING as either a postgres:// / postgresql://
# URI or an Npgsql key/value string (Host=...;Port=...;Database=...;Username=...;Password=...;SSL Mode=...)
# and passes it to pg_dump as PGHOST/PGPORT/PGDATABASE/PGUSER/PGPASSWORD/PGSSLMODE.
# `--parse-only` prints the resolved PG* variables (password redacted) without running pg_dump.
# Sourcing this file only defines the parsing functions.

hemou_pg_percent_decode() {
  local s="${1//\\/\\\\}"
  printf '%b' "${s//%/\\x}"
}

hemou_pg_set_sslmode() {
  local normalized="${1,,}"
  normalized="${normalized//-/}"
  case "${normalized}" in
    disable) PGSSLMODE="disable" ;;
    allow) PGSSLMODE="allow" ;;
    prefer) PGSSLMODE="prefer" ;;
    require) PGSSLMODE="require" ;;
    verifyca) PGSSLMODE="verify-ca" ;;
    verifyfull) PGSSLMODE="verify-full" ;;
    *)
      echo "[pre-migration-backup] ERROR: unsupported SSL mode '$1'" >&2
      return 1
      ;;
  esac
}

hemou_pg_assign_npgsql_key() {
  local key="${1,,}"
  local value="$2"
  key="${key// /}"
  key="${key//_/}"
  case "${key}" in
    host | server) PGHOST="${value}" ;;
    port) PGPORT="${value}" ;;
    database | initialcatalog | db) PGDATABASE="${value}" ;;
    username | userid | user | uid) PGUSER="${value}" ;;
    password | pwd | psw) PGPASSWORD="${value}" ;;
    sslmode) hemou_pg_set_sslmode "${value}" ;;
    *) echo "[pre-migration-backup] Ignoring unsupported connection string key '$1'" >&2 ;;
  esac
}

hemou_pg_parse_uri() {
  local rest="${1#*://}" query="" authority path="" userinfo="" hostport pair
  if [[ "${rest}" == *\?* ]]; then
    query="${rest#*\?}"
    rest="${rest%%\?*}"
  fi
  authority="${rest%%/*}"
  [[ "${rest}" == */* ]] && path="${rest#*/}"
  hostport="${authority}"
  if [[ "${authority}" == *@* ]]; then
    userinfo="${authority%@*}"
    hostport="${authority##*@}"
  fi
  if [[ -n "${userinfo}" ]]; then
    PGUSER="$(hemou_pg_percent_decode "${userinfo%%:*}")"
    [[ "${userinfo}" == *:* ]] && PGPASSWORD="$(hemou_pg_percent_decode "${userinfo#*:}")"
  fi
  if [[ "${hostport}" == \[* ]]; then
    PGHOST="${hostport%%]*}"
    PGHOST="${PGHOST#[}"
    hostport="${hostport#*]}"
    [[ "${hostport}" == :* ]] && PGPORT="${hostport#:}"
  else
    PGHOST="${hostport%%:*}"
    [[ "${hostport}" == *:* ]] && PGPORT="${hostport#*:}"
  fi
  PGHOST="$(hemou_pg_percent_decode "${PGHOST}")"
  [[ -n "${path}" ]] && PGDATABASE="$(hemou_pg_percent_decode "${path}")"
  local IFS='&'
  for pair in ${query}; do
    if [[ "${pair%%=*}" == "sslmode" ]]; then
      hemou_pg_set_sslmode "$(hemou_pg_percent_decode "${pair#*=}")" || return 1
    fi
  done
}

hemou_pg_parse_npgsql() {
  local s="$1" n="${#1}" i=0 key value c q last_key="" last_value=""
  while (( i < n )); do
    key=""
    while (( i < n )) && [[ "${s:i:1}" != "=" && "${s:i:1}" != ";" ]]; do
      key+="${s:i:1}"
      i=$((i + 1))
    done
    key="${key#"${key%%[![:space:]]*}"}"
    key="${key%"${key##*[![:space:]]}"}"
    if (( i >= n )) || [[ "${s:i:1}" == ";" ]]; then
      i=$((i + 1))
      # Lenient: a segment without '=' is treated as part of the previous unquoted value
      # (e.g. Password=p@ss;word). Quote values containing ';' to avoid ambiguity.
      if [[ -n "${key}" && -n "${last_key}" ]]; then
        last_value+=";${key}"
        hemou_pg_assign_npgsql_key "${last_key}" "${last_value}" || return 1
      fi
      continue
    fi
    i=$((i + 1))
    while (( i < n )) && [[ "${s:i:1}" == [[:space:]] ]]; do i=$((i + 1)); done
    value=""
    c="${s:i:1}"
    if [[ "${c}" == '"' || "${c}" == "'" ]]; then
      q="${c}"
      i=$((i + 1))
      while (( i < n )); do
        c="${s:i:1}"
        if [[ "${c}" == "${q}" ]]; then
          if [[ "${s:i+1:1}" == "${q}" ]]; then
            value+="${q}"
            i=$((i + 2))
            continue
          fi
          i=$((i + 1))
          break
        fi
        value+="${c}"
        i=$((i + 1))
      done
      while (( i < n )) && [[ "${s:i:1}" != ";" ]]; do i=$((i + 1)); done
      last_key=""
    else
      while (( i < n )) && [[ "${s:i:1}" != ";" ]]; do
        value+="${s:i:1}"
        i=$((i + 1))
      done
      value="${value%"${value##*[![:space:]]}"}"
      last_key="${key}"
    fi
    i=$((i + 1))
    last_value="${value}"
    hemou_pg_assign_npgsql_key "${key}" "${value}" || return 1
  done
}

# Sets PGHOST/PGPORT/PGDATABASE/PGUSER/PGPASSWORD/PGSSLMODE (unexported) from a URI or Npgsql string.
hemou_pg_env_from_connection_string() {
  PGHOST="" PGPORT="" PGDATABASE="" PGUSER="" PGPASSWORD="" PGSSLMODE=""
  if [[ "$1" =~ ^postgres(ql)?:// ]]; then
    hemou_pg_parse_uri "$1" || return 1
  else
    hemou_pg_parse_npgsql "$1" || return 1
  fi
  if [[ -z "${PGHOST}" ]]; then
    echo "[pre-migration-backup] ERROR: connection string has no host" >&2
    return 1
  fi
}

hemou_pg_print_env() {
  echo "PGHOST=${PGHOST}"
  echo "PGPORT=${PGPORT}"
  echo "PGDATABASE=${PGDATABASE}"
  echo "PGUSER=${PGUSER}"
  if [[ -n "${PGPASSWORD}" ]]; then echo "PGPASSWORD=<redacted>"; else echo "PGPASSWORD="; fi
  echo "PGSSLMODE=${PGSSLMODE}"
}

if [[ "${BASH_SOURCE[0]}" != "$0" ]]; then
  return 0
fi

set -euo pipefail

if [[ "${1:-}" == "--parse-only" ]]; then
  : "${HEMOU_PROD_DB_CONNECTION_STRING:?HEMOU_PROD_DB_CONNECTION_STRING is required}"
  hemou_pg_env_from_connection_string "${HEMOU_PROD_DB_CONNECTION_STRING}"
  hemou_pg_print_env
  exit 0
fi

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
  hemou_pg_env_from_connection_string "${HEMOU_PROD_DB_CONNECTION_STRING}"
  for var in PGHOST PGPORT PGDATABASE PGUSER PGPASSWORD PGSSLMODE; do
    if [[ -n "${!var}" ]]; then export "${var?}"; else unset "${var}"; fi
  done
  pg_dump -Fc -f "${DUMP_PATH}"
else
  PG_CONTAINER="${HEMOU_PG_CONTAINER:-hemou-pg}"
  PG_DB="${HEMOU_PG_DB:-hemou}"
  PG_USER="${HEMOU_PG_USER:-hemou}"
  docker exec "${PG_CONTAINER}" pg_dump -U "${PG_USER}" -d "${PG_DB}" -Fc > "${DUMP_PATH}"
fi

SHA256="$(sha256sum "${DUMP_PATH}" | awk '{print $1}')"
printf '{"completedAtUtc":"%s","sha256":"%s","target":"%s"}\n' "${TS}" "${SHA256}" "${DUMP_PATH}" > "${MARKER_PATH}"
echo "[pre-migration-backup] Wrote marker: ${MARKER_PATH}"

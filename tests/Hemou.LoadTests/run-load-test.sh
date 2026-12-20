#!/usr/bin/env bash
set -euo pipefail

PLAN="${1:-search.jmx}"
HOST="${HEMOU_LOAD_HOST:-localhost}"
PORT="${HEMOU_LOAD_PORT:-8443}"
PROTOCOL="${HEMOU_LOAD_PROTOCOL:-https}"
USERS="${HEMOU_LOAD_USERS:-50}"
RAMP="${HEMOU_LOAD_RAMP_SECONDS:-30}"
DURATION="${HEMOU_LOAD_DURATION_SECONDS:-120}"
TOKEN="${HEMOU_LOAD_BEARER_TOKEN:-}"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT_DIR="${SCRIPT_DIR}/out/$(basename "${PLAN}" .jmx)-$(date -u +%Y%m%dT%H%M%SZ)"
mkdir -p "${OUT_DIR}/report"

docker build -t hemou/jmeter:5.6.3 "${SCRIPT_DIR}"

docker run --rm \
  -v "${SCRIPT_DIR}:/tests:ro" \
  -v "${OUT_DIR}:/out" \
  hemou/jmeter:5.6.3 \
  -n -t "/tests/${PLAN}" \
  -Jhost="${HOST}" \
  -Jport="${PORT}" \
  -Jprotocol="${PROTOCOL}" \
  -Jusers="${USERS}" \
  -JrampSeconds="${RAMP}" \
  -JdurationSeconds="${DURATION}" \
  -JbearerToken="${TOKEN}" \
  -l /out/results.jtl \
  -e -o /out/report

echo "Load test report written to: ${OUT_DIR}/report/index.html"

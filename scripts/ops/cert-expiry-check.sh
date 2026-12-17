#!/usr/bin/env bash
set -euo pipefail

# Checks TLS certificate expiry (mounted file or live HTTPS endpoint) and pushes
# hemou_tls_cert_expiry_timestamp_seconds to Prometheus Pushgateway.

PUSHGATEWAY_URL="${HEMOU_PUSHGATEWAY_URL:-http://127.0.0.1:9091}"
CERT_FILE="${HEMOU_TLS_CERT_FILE:-}"
HOSTNAME="${HEMOU_PUBLIC_HOSTNAME:-localhost}"
PORT="${HEMOU_HTTPS_PORT:-443}"

if [[ -n "${CERT_FILE}" && -f "${CERT_FILE}" ]]; then
  END_DATE="$(openssl x509 -in "${CERT_FILE}" -noout -enddate | cut -d= -f2)"
else
  END_DATE="$(echo | openssl s_client -servername "${HOSTNAME}" -connect "${HOSTNAME}:${PORT}" 2>/dev/null \
    | openssl x509 -noout -enddate | cut -d= -f2)"
fi

EXPIRY_EPOCH="$(date -u -d "${END_DATE}" +%s)"
echo "[cert-expiry-check] Certificate expires at ${END_DATE} (epoch=${EXPIRY_EPOCH})"

cat <<EOF | curl -sS --max-time 5 --data-binary @- "${PUSHGATEWAY_URL}/metrics/job/hemou_tls"
# TYPE hemou_tls_cert_expiry_timestamp_seconds gauge
hemou_tls_cert_expiry_timestamp_seconds ${EXPIRY_EPOCH}
EOF

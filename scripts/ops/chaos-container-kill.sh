#!/usr/bin/env bash
set -euo pipefail

TARGET_CONTAINER="${1:-hemou-api}"
TIMEOUT_SECONDS="${HEMOU_CHAOS_TIMEOUT_SECONDS:-60}"

INITIAL_RESTARTS="$(docker inspect --format '{{.RestartCount}}' "${TARGET_CONTAINER}")"
echo "[chaos] Initial RestartCount for ${TARGET_CONTAINER}: ${INITIAL_RESTARTS}"

echo "[chaos] Killing ${TARGET_CONTAINER}..."
docker kill "${TARGET_CONTAINER}" >/dev/null

DEADLINE=$(( $(date +%s) + TIMEOUT_SECONDS ))
while [[ $(date +%s) -lt ${DEADLINE} ]]; do
  STATUS="$(docker inspect --format '{{.State.Health.Status}}' "${TARGET_CONTAINER}" 2>/dev/null || echo "starting")"
  RESTARTS="$(docker inspect --format '{{.RestartCount}}' "${TARGET_CONTAINER}" 2>/dev/null || echo "0")"
  if [[ "${STATUS}" == "healthy" && "${RESTARTS}" -gt "${INITIAL_RESTARTS}" ]]; then
    echo "[chaos] PASSED: ${TARGET_CONTAINER} recovered to healthy (RestartCount=${RESTARTS})."
    exit 0
  fi
  sleep 2
done

echo "[chaos] FAILED: ${TARGET_CONTAINER} did not recover to healthy within ${TIMEOUT_SECONDS}s." >&2
exit 1

#!/usr/bin/env bash
set -euo pipefail

# Syncs local or SeaweedFS blob data to an off-host S3-compatible bucket using rclone (MIT).
# Configure rclone remote via RCLONE_CONFIG_* env vars or ~/.config/rclone/rclone.conf.

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
OFFHOST_TARGET="${HEMOU_OFFHOST_S3_TARGET:?HEMOU_OFFHOST_S3_TARGET is required (e.g. offhost-s3:hemou-blobs-dr)}"

if [[ -n "${HEMOU_BLOB_SOURCE_PATH:-}" ]]; then
  SOURCE_PATH="${HEMOU_BLOB_SOURCE_PATH}"
else
  # Compose prefixes named volumes with the project name (COMPOSE_PROJECT_NAME from the environment
  # or .env, else the normalized repository directory name). HEMOU_BLOB_VOLUME overrides the full name.
  if [[ -n "${HEMOU_BLOB_VOLUME:-}" ]]; then
    BLOB_VOLUME="${HEMOU_BLOB_VOLUME}"
  else
    PROJECT_NAME="${COMPOSE_PROJECT_NAME:-}"
    if [[ -z "${PROJECT_NAME}" && -f "${REPO_ROOT}/.env" ]]; then
      PROJECT_NAME="$(grep -E '^[[:space:]]*COMPOSE_PROJECT_NAME[[:space:]]*=' "${REPO_ROOT}/.env" | tail -n 1 | cut -d= -f2- | tr -d "\"' \r\t" || true)"
    fi
    PROJECT_NAME="${PROJECT_NAME:-$(basename "${REPO_ROOT}")}"
    PROJECT_NAME="$(printf '%s' "${PROJECT_NAME}" | tr '[:upper:]' '[:lower:]' | tr -cd 'a-z0-9_-' | sed 's/^[^a-z0-9]*//')"
    BLOB_VOLUME="${PROJECT_NAME}_hemou_blob_data"
  fi
  if ! SOURCE_PATH="$(docker volume inspect --format '{{.Mountpoint}}' "${BLOB_VOLUME}" 2>/dev/null)"; then
    echo "[blob-offhost-sync] ERROR: blob volume '${BLOB_VOLUME}' does not exist. Set COMPOSE_PROJECT_NAME, HEMOU_BLOB_VOLUME, or HEMOU_BLOB_SOURCE_PATH (see 'docker volume ls')." >&2
    exit 1
  fi
fi

if [[ ! -d "${SOURCE_PATH}" ]]; then
  echo "[blob-offhost-sync] ERROR: blob source directory '${SOURCE_PATH}' does not exist or is not readable." >&2
  exit 1
fi

if ! command -v rclone >/dev/null 2>&1; then
  echo "[blob-offhost-sync] rclone (MIT) is required. Install rclone or use an S3-compatible CLI." >&2
  exit 1
fi

echo "[blob-offhost-sync] Syncing ${SOURCE_PATH} -> ${OFFHOST_TARGET}..."
rclone sync "${SOURCE_PATH}" "${OFFHOST_TARGET}" --checksum --fast-list --transfers 4
echo "[blob-offhost-sync] Completed."
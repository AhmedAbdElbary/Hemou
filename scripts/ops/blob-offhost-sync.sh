#!/usr/bin/env bash
set -euo pipefail

# Syncs local or SeaweedFS blob data to an off-host S3-compatible bucket using rclone (MIT).
# Configure rclone remote via RCLONE_CONFIG_* env vars or ~/.config/rclone/rclone.conf.

SOURCE_PATH="${HEMOU_BLOB_SOURCE_PATH:-/var/lib/docker/volumes/hemou_blob_data/_data}"
OFFHOST_TARGET="${HEMOU_OFFHOST_S3_TARGET:?HEMOU_OFFHOST_S3_TARGET is required (e.g. offhost-s3:hemou-blobs-dr)}"

if ! command -v rclone >/dev/null 2>&1; then
  echo "[blob-offhost-sync] rclone (MIT) is required. Install rclone or use an S3-compatible CLI." >&2
  exit 1
fi

echo "[blob-offhost-sync] Syncing ${SOURCE_PATH} -> ${OFFHOST_TARGET}..."
rclone sync "${SOURCE_PATH}" "${OFFHOST_TARGET}" --checksum --fast-list --transfers 4
echo "[blob-offhost-sync] Completed."

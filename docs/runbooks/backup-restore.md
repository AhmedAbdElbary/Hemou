# Backup & Restore Runbook

## 1. Local Mode (Logical Dump + Blob Archive)
- **Run backup:**
  ```bash
  ./scripts/ops/backup-local.sh
  ```
  Produces `hemou.pg.dump` (`pg_dump -Fc`), `blobs.tar.gz`, `blobs.manifest` (one `sha256  relative/path` line per blob file), and `manifest.sha256` under `HEMOU_BACKUP_TARGET`, prunes backups older than `HEMOU_BACKUP_RETENTION_DAYS`, and pushes `hemou_backup_last_success_timestamp_seconds` / `hemou_backup_last_status` to Pushgateway.
  The blob volume is the Compose-project-prefixed `<project>_hemou_blob_data` (project = `COMPOSE_PROJECT_NAME` from the environment or `.env`, else the normalized repository directory name); override the full name with `HEMOU_BLOB_VOLUME`. The backup fails fast if the volume does not exist.
- **Verify restore (automated clean-container test):**
  ```bash
  ./scripts/ops/restore-verify-local.sh
  ```
  Validates SHA-256 checksums, extracts `blobs.tar.gz` to a temporary directory and re-hashes every file against `blobs.manifest` (file count must match), restores into a throwaway `pgvector` container, and checks `hemou_meta.schemaversions`, `knowledge.documents`, and `audit.audit_entries`.

## 2. Production Mode (Managed PITR + Off-Host Blobs)
- **Database:** Managed PostgreSQL automated PITR (RPO <= 15 min). Verify via:
  ```bash
  HEMOU_PITR_VERIFY_CONNECTION_STRING="Host=...;SSL Mode=VerifyFull" HEMOU_ASSERT_RPO=true ./scripts/ops/prod-pitr-verify.sh
  ```
- **Blobs:** Sync to off-host S3-compatible bucket via `rclone` (MIT):
  ```bash
  HEMOU_OFFHOST_S3_TARGET="offhost-s3:hemou-blobs-dr" ./scripts/ops/blob-offhost-sync.sh
  ```
    The source defaults to the mountpoint of the project-prefixed `<project>_hemou_blob_data` volume (same resolution as `backup-local.sh`; override the volume with `HEMOU_BLOB_VOLUME` or the directory with `HEMOU_BLOB_SOURCE_PATH`). The script fails fast if the volume or directory does not exist.
- **Pre-migration gate:** Run `scripts/ops/pre-migration-backup.sh` (or `.ps1`) with `HEMOU_DEPLOYMENT_MODE=Production` before any schema upgrade so `Hemou:Database:PreMigrationBackupMarkerPath` is fresh. `HEMOU_PROD_DB_CONNECTION_STRING` may be a `postgresql://` URI or an Npgsql string (`Host=...;Port=...;Database=...;Username=...;Password=...;SSL Mode=VerifyFull`); it is converted to `PG*` environment variables for `pg_dump`. Quote values containing `;` (`Password="a;b"`). Check the parsed values (password redacted) with `--parse-only` / `-ParseOnly`; smoke tests live in `scripts/ops/tests/`.
- **Config/cert bundle:** Capture `.env`, TLS certs, Compose files, and the `docker/` config directory off-host with `scripts/ops/bootstrap-archive.sh`; `scripts/ops/reprovision-vm.sh` restores it (see [`dr-drill.md`](dr-drill.md)).

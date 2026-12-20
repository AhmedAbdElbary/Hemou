# Backup & Restore Runbook

## 1. Local Mode (Logical Dump + Blob Archive)
- **Run backup:**
  ```bash
  ./scripts/ops/backup-local.sh
  ```
  Produces `hemou.pg.dump` (`pg_dump -Fc`), `blobs.tar.gz`, and `manifest.sha256` under `HEMOU_BACKUP_TARGET`, prunes backups older than `HEMOU_BACKUP_RETENTION_DAYS`, and pushes `hemou_backup_last_success_timestamp_seconds` / `hemou_backup_last_status` to Pushgateway.
- **Verify restore (automated clean-container test):**
  ```bash
  ./scripts/ops/restore-verify-local.sh
  ```
  Validates SHA-256 checksums, restores into a throwaway `pgvector` container, and checks `hemou_meta.schemaversions`, `knowledge.documents`, and `audit.audit_entries`.

## 2. Production Mode (Managed PITR + Off-Host Blobs)
- **Database:** Managed PostgreSQL automated PITR (RPO <= 15 min). Verify via:
  ```bash
  HEMOU_PITR_VERIFY_CONNECTION_STRING="Host=...;SSL Mode=VerifyFull" HEMOU_ASSERT_RPO=true ./scripts/ops/prod-pitr-verify.sh
  ```
- **Blobs:** Sync to off-host S3-compatible bucket via `rclone` (MIT):
  ```bash
  HEMOU_OFFHOST_S3_TARGET="offhost-s3:hemou-blobs-dr" ./scripts/ops/blob-offhost-sync.sh
  ```
- **Pre-migration gate:** Run `scripts/ops/pre-migration-backup.sh` before any schema upgrade so `Hemou:Database:PreMigrationBackupMarkerPath` is fresh.

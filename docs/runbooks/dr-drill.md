# Disaster Recovery (DR) Drill Runbook

## 1. Recovery Objectives & SPOF Trade-offs
- **RPO <= 15 minutes** via Managed PostgreSQL PITR + periodic off-host blob sync (`scripts/ops/blob-offhost-sync.sh`).
- **RTO <= 2 hours** via scripted single-VM re-provisioning (`scripts/ops/reprovision-vm.sh`).
- **Single-VM SPOF mitigation:** Process crashes auto-recover in seconds via `restart: unless-stopped` + healthchecks (`scripts/ops/chaos-container-kill.sh`). Full VM loss uses `reprovision-vm.sh` on a fresh host; zero-downtime OS patching / multi-VM HA is out of scope for `v1.0.0`.
- **Local-mode targets:** Best-effort RPO (daily dump schedule) and RTO verified via `scripts/ops/restore-verify-local.sh`.

## 2. Drill Procedure
1. Provision a fresh target VM and a PITR-restored PostgreSQL branch/clone.
2. Verify PITR lag and schema integrity:
   ```bash
   HEMOU_PITR_VERIFY_CONNECTION_STRING="..." HEMOU_ASSERT_RPO=true ./scripts/ops/prod-pitr-verify.sh
   ```
3. Re-provision the application VM from off-host `.env` + certs archive:
   ```bash
   HEMOU_BOOTSTRAP_ARCHIVE=/mnt/dr/hemou-bootstrap.tar.gz ./scripts/ops/reprovision-vm.sh
   ```
4. Run chaos container-kill verification:
   ```bash
   ./scripts/ops/chaos-container-kill.sh hemou-api
   ```

## 3. Compliance Evidence Record Template

| Field | Value |
| :--- | :--- |
| **Drill Date (UTC)** | `YYYY-MM-DDTHH:MM:SSZ` |
| **Operator** | `<name>` |
| **Environment** | `Production-DR-Clone` / `Local` |
| **PITR Target Timestamp (UTC)** | `YYYY-MM-DDTHH:MM:SSZ` |
| **Measured RPO (seconds)** | `<value> (target <= 900s)` |
| **Measured RTO (minutes)** | `<value> (target <= 120m)` |
| **Integrity Checks** | `schemaversions=__`, `documents=__`, `audit_entries=__`, `VerifyAuditChain=valid` |
| **Chaos Kill Recovery** | `RestartCount +1, healthy in __s` |
| **Sign-off** | `<approver>` |

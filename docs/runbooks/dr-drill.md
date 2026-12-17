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
3. Re-provision the application VM from the off-host bootstrap archive (`.env`, TLS certs, and the deployment bundle: `docker-compose.yml`, `docker-compose.prod.yml`, and the `docker/` config directory). Capture it on the production VM after every config/cert change and copy it off-host (it contains secrets; store it encrypted). A mounted certs directory outside `docker/` (`HEMOU_MOUNTED_CERTS_DIR`) must be archived separately.
   ```bash
   # On the production VM (capture):
   HEMOU_APP_DIR=/opt/hemou HEMOU_BOOTSTRAP_ARCHIVE=/mnt/dr/hemou-bootstrap.tar.gz ./scripts/ops/bootstrap-archive.sh
   # On the fresh VM (restore + start):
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

## 4. Recorded Drills

### 2026-12-02 — Local mode (M11 benchmark stack)

Production PITR and VM re-provisioning were **not** exercised (no managed PostgreSQL or second host in the local environment), so production RPO/RTO remain unmeasured.

| Field | Value |
| :--- | :--- |
| **Drill Date (UTC)** | `2026-12-02` |
| **Operator** | M11 Milestone Lead (automated scripts) |
| **Environment** | `Local` (Docker Desktop, 1 vCPU / 4.8 GB VM) |
| **Backup** | `scripts/ops/backup-local.ps1`: `hemou.pg.dump` 1,488,455 B, `blobs.tar.gz` 2,751 B, `manifest.sha256` |
| **Measured RPO / RTO** | Not measured (local mode uses on-demand dumps) |
| **Integrity Checks** | `scripts/ops/restore-verify-local.ps1` PASS: `schemaversions=20`, `documents=63`, `audit_entries=1902` (identical to live), `VerifyAuditChain=valid` (`checkedEntries=1902`, `missingPayloads=0`) |
| **Chaos Kill Recovery** | `scripts/ops/chaos-container-kill.ps1` (SIGKILL of host PID): `api` RestartCount +1, healthy in 9–11 s; `pg` +1, 14 s; `caddy` +1, 19 s; no data loss (63 / 1902 before and after) |
| **Sign-off** | Pending M11 Deep Audit |

Full results: [`../capacity-and-sizing.md`](../capacity-and-sizing.md) §3.

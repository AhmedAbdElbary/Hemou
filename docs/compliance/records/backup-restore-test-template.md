# Backup / Restore & DR Drill Record Template

- **Record ID:** `YYYY-MM-DD-env`
- **Date (UTC):** `YYYY-MM-DDTHH:MM:SSZ`
- **Operator / Reviewer:** `<name / principal>`
- **Environment:** `Production` | `Staging` | `Local`
- **Test Type:** `Scheduled Restore Verification` | `Full DR Drill`
- **Runbook Used:** `docs/runbooks/backup-restore.md` | `docs/runbooks/dr-drill.md`

## Scope & Targets

- **RPO Target:** `<= 15 min` (Production PITR) / `<local schedule>` (Local)
- **RTO Target:** `<= 2 h` (Production)
- **Measured RPO:** `<value>`
- **Measured RTO:** `<value>`

## Verification Checklist

- [ ] Pre-restore target environment provisioned cleanly (fresh DB / fresh host).
- [ ] PostgreSQL backup / PITR restored (`pgvector` and DbUp schema version verified).
- [ ] Blob store (`knowledge.blobs` / SeaweedFS / off-host S3) restored and sample content hashes verified.
- [ ] Application health checks (`/healthz`, `/readyz`) passed.
- [ ] Audit hash chain verified (`GET /api/audit/verify` returned `Valid` or expected `ValidPayloadExpired`).
- [ ] Sample search and cited chat verified against restored data.

## Outcome & Follow-ups

- **Result:** `Pass` | `Fail`
- **Issues / Deviations:** `<none or details>`
- **Sign-off:** `<reviewer name and date>`

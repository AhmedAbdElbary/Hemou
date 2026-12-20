# Hemou Compliance Pack (`COMP-2`)

Concise operational governance controls aligned with **ISO/IEC 27001:2022 Annex A** and **AICPA SOC 2 Trust Services Criteria (TSC)** for Hemou `v1.0.0`.

## Document Index

| Document | Purpose |
| :--- | :--- |
| [`access-review.md`](access-review.md) | Quarterly access review procedure using `GET /api/admin/access-review` + IdP verification |
| [`data-subject-requests.md`](data-subject-requests.md) | GDPR DSR export/delete flow, deletion/redaction/pseudonymization/retention scope, audit tombstones, and 30-day SLA |
| [`data-retention-policy.md`](data-retention-policy.md) | Retention schedules for audit payloads/envelopes, DSR records, source blobs, and backups |
| [`vulnerability-management.md`](vulnerability-management.md) | Weekly scanning cadence (`dependabot`, `dotnet`, `npm`, `gitleaks`) and remediation SLAs |
| [`change-management.md`](change-management.md) | PR review, CI gates, tagged releases, and forward-only DbUp migration safety |
| [`incident-response.md`](incident-response.md) | Alertmanager detection, triage, containment, recovery, audit-chain check, and post-mortem |
| [`evidence-collection.md`](evidence-collection.md) | Recurring audit/compliance evidence inventory and storage locations |
| [`records/backup-restore-test-template.md`](records/backup-restore-test-template.md) | Template for recording backup/restore tests and DR drills |

## Control Mapping

| Control Area | Hemou Implementation | ISO 27001:2022 Annex A | SOC 2 TSC |
| :--- | :--- | :--- | :--- |
| **Access Review & RBAC** | `GET /api/admin/access-review`, OIDC JWT RBAC (`ADR-0008`), document ACLs | `A.5.15`, `A.5.18`, `A.8.2`, `A.8.3` | `CC6.1`, `CC6.2`, `CC6.3` |
| **Audit Logging & Integrity** | M6 hash-chained `audit.audit_entries` (`ADR-0010`), `GET /api/audit/verify` | `A.8.15` | `CC7.2`, `CC7.3` |
| **Data Retention & Privacy** | Payload separation (`Hemou:Audit:PayloadRetentionDays`), DSR (`COMP-1`), blob retention | `A.5.33`, `A.5.34`, `A.8.10` | `C1.2`, `P4.2`, `P4.3` |
| **Vulnerability Management** | Weekly CI/Dependabot, `dotnet list package --vulnerable`, `npm audit`, `gitleaks` | `A.8.8` | `CC7.1` |
| **Change Management** | Protected branches, PR review, CI green, tagged release, DbUp pre-migration backup gate | `A.8.32`, `A.8.25`, `A.8.29` | `CC8.1` |
| **Incident Response & DR** | Alertmanager rules, runbooks (`docs/runbooks/`), PITR/restore drills, audit verification | `A.5.24`–`A.5.28`, `A.5.30`, `A.8.13` | `CC7.4`, `CC7.5`, `A1.2`, `A1.3` |

## Related Operational Runbooks

Operational procedures live under `docs/runbooks/`:
- [`deploy.md`](../runbooks/deploy.md) — Production and local deployment steps
- [`rollback.md`](../runbooks/rollback.md) — Application rollback procedure
- [`backup-restore.md`](../runbooks/backup-restore.md) — PostgreSQL PITR/dump and blob restore
- [`dr-drill.md`](../runbooks/dr-drill.md) — Full DR drill onto a fresh host
- [`secret-rotation.md`](../runbooks/secret-rotation.md) — Key, token, and credential rotation
- [`model-swap.md`](../runbooks/model-swap.md) — Switching Ollama / vLLM / hosted AI models
- [`tls-certificates.md`](../runbooks/tls-certificates.md) — ACME / mounted TLS certificate renewal
- [`observability.md`](../runbooks/observability.md) — OTel, Prometheus, Alertmanager, and dashboards

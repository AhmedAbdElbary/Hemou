# Compliance Evidence Collection

**Controls:** ISO 27001 `A.5.33`, `A.8.15`, `A.8.32` | SOC 2 `CC7.2`, `CC8.1`, `A1.3`

## Recurring Evidence Inventory

| Evidence Artifact | Cadence | Source / Command | Storage Location |
| :--- | :--- | :--- | :--- |
| **CI Build & Test Logs** | Every PR & release tag | GitHub Actions workflow runs (`dotnet build -warnaserror`, `Architecture`, `Api`, `Security` tests, `gitleaks`) | GitHub Actions artifacts / run logs |
| **Release Notes & Digests** | Every release (`v1.0.0`) | Annotated Git tag + `CHANGELOG` / GitHub Release + pinned container digests | GitHub Releases |
| **Audit Log Exports & Chain Verification** | Monthly / per-incident | `GET /api/audit/export?format=json` and `GET /api/audit/verify` | Restricted compliance archive |
| **Access Review Exports** | Quarterly | `GET /api/admin/access-review?format=json` (and `?format=csv`) + Keycloak realm role export | Restricted compliance archive ([`access-review.md`](access-review.md)) |
| **Backup & Restore Test Records** | Quarterly (or after schema/infra changes) | Executed per [`../runbooks/backup-restore.md`](../runbooks/backup-restore.md) | `docs/compliance/records/` (from [`records/backup-restore-test-template.md`](records/backup-restore-test-template.md)) |
| **DR Drill Records** | Semi-annually | Executed per [`../runbooks/dr-drill.md`](../runbooks/dr-drill.md) | `docs/compliance/records/` |
| **Vulnerability Scan Reports** | Weekly | Dependabot alerts, `dotnet list package --vulnerable`, `npm audit`, `gitleaks` | GitHub Security / CI logs |

# Incident Response

**Controls:** ISO 27001 `A.5.24`–`A.5.28`, `A.5.30` | SOC 2 `CC7.4`, `CC7.5`

## 1. Detect
- **Automated Alerts:** Alertmanager fires on availability error-budget burn, elevated HTTP 5xx, search/chat latency breaches, outbox/ingestion queue backlog, backup failures, or expiring TLS certificates. See [`../runbooks/observability.md`](../runbooks/observability.md).
- **Manual Reports:** Security/privacy reports or anomalous audit entries.

## 2. Triage
- Assess severity (P1 Critical outage/breach, P2 Major degradation, P3 Minor).
- Inspect OpenTelemetry traces/metrics in Aspire Dashboard / Perses and recent `audit.audit_entries` (`GET /api/audit`).

## 3. Contain
- Isolate compromised credentials or OIDC clients immediately via Keycloak and [`../runbooks/secret-rotation.md`](../runbooks/secret-rotation.md).
- If an AI model or external integration is misbehaving, switch or disable via [`../runbooks/model-swap.md`](../runbooks/model-swap.md) or Admin configuration.
- For TLS/proxy issues, follow [`../runbooks/tls-certificates.md`](../runbooks/tls-certificates.md).

## 4. Eradicate & Recover
- Roll back faulty application deployments via [`../runbooks/rollback.md`](../runbooks/rollback.md) or re-deploy patched images via [`../runbooks/deploy.md`](../runbooks/deploy.md).
- If data corruption or host loss occurred, restore from managed PostgreSQL PITR / logical dump + blob backup via [`../runbooks/backup-restore.md`](../runbooks/backup-restore.md) or [`../runbooks/dr-drill.md`](../runbooks/dr-drill.md).

## 5. Audit Chain Verification (Mandatory)
Before declaring recovery complete:
1. Run `GET /api/audit/verify` as `Admin`.
2. Confirm `status` is `Valid` (or `ValidPayloadExpired` only for expected retention-purged payloads) and `brokenAtSequence` is `null`.
3. Export the incident window audit log via `GET /api/audit/export?from=...&to=...&format=json` as evidence.

## 6. Post-Mortem
- Complete a blameless post-mortem within 5 business days covering timeline, root cause, SLO/RPO/RTO impact, and preventive action items.

# Data Retention Policy

**Policy version:** `Hemou:Compliance:RetentionPolicyVersion` (default `"1.0"`)  
**Controls:** ISO 27001 `A.5.33`, `A.5.34`, `A.8.10` | SOC 2 `C1.2`, `P4.2`, `P4.3`

## Retention Schedule

| Data Category | Storage / Table | Configuration Key | Default / Policy | Expiry & Disposal Action |
| :--- | :--- | :--- | :--- | :--- |
| **Audit Entry Envelopes** | `audit.audit_entries` | *(immutable)* | Retained indefinitely | Never deleted (`BEFORE UPDATE OR DELETE` trigger enforced); preserves SHA-256 hash chain |
| **Audit Payloads (PII-redacted)** | `audit.audit_payloads` | `Hemou:Audit:PayloadRetentionDays` | `90` days | Purged by `AuditRetentionWorker` after expiry; `RetentionPayloadPurged` tombstone appended |
| **DSR Request Records** | `identity.data_subject_requests` | `Hemou:Privacy:DsrRecordRetentionDays` | `365` days (configured per deployment) | Expired DSR metadata purged after retention window; audit tombstones remain |
| **Original Source Blobs** | `knowledge.blobs` + object/FS store | *(source-record policy)* | Retained while referenced by active or retained source records | Content-addressed (`SHA-256`); garbage-collected only when `reference_count = 0` |
| **Derived Metadata & Search Index** | `knowledge.documents`, `retrieval.chunks`, `retrieval.document_metadata` | *(active lifecycle)* | Retained while document is active; PII-tagged fields redacted on DSR Delete | Atomic redaction across Knowledge and Retrieval projections (Decision X1) |
| **Database & Blob Backups** | Managed PG PITR / local dumps + off-host blob backup | `Hemou:Backup:RetentionDays` | `30` days (or per environment policy) | Automated expiry/rotation of snapshots and backup artifacts; see [`../runbooks/backup-restore.md`](../runbooks/backup-restore.md) |

## Reconciliation with Immutable Audit Log

- Deleting `audit.audit_entries` rows is prohibited by database triggers and domain invariants.
- When audit payloads expire (`Hemou:Audit:PayloadRetentionDays`) or are removed for a GDPR DSR Delete (`COMP-1`), only `audit.audit_payloads` rows are removed and a tombstone entry is appended to `audit.audit_entries`.
- `GET /api/audit/verify` continues to report the hash chain as valid (`ValidPayloadExpired` when payloads have been purged).

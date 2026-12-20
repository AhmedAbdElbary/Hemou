# Data Subject Requests (DSR) Runbook (`COMP-1`)

Operational and compliance guide for GDPR-style Data Subject Requests (Export & Delete) implemented in Hemou (`ADR-0015`).

## 1. API Endpoints & Authorization

All endpoints live under `/api/privacy/data-subject-requests` and require an authenticated JWT (`RequireAuthorization()`):

| Endpoint | Behavior |
| :--- | :--- |
| `POST /api/privacy/data-subject-requests` | Body: `{ "type": "Export" \| "Delete", "subjectId": string \| null, "reason": string \| null, "subjectAliases"?: string[] \| null }`. `null` `subjectId` targets the caller's own `sub`. For `Delete`, self-requests automatically derive aliases (`name`, `preferred_username`, `email`, `given_name` + `family_name`) from caller claims; Admin requests may optionally supply `subjectAliases` (backward compatible when omitted). Aliases shorter than 3 characters are ignored. Returns `202 Accepted` (`DataSubjectRequestResponse`), `400` on invalid `type`, `403` if a non-Admin targets another `subjectId`. |
| `GET /api/privacy/data-subject-requests?subjectId=` | Lists requests newest first (`200`). Non-Admin callers only see their own; passing another `subjectId` returns `403`. |
| `GET /api/privacy/data-subject-requests/{id}` | Returns `200` for owner or `Admin`, `404` if not found or owned by another user. |
| `GET /api/privacy/data-subject-requests/{id}/export` | Downloads `hemou-dsr-export-{id}.json` (`200 application/json`). Returns `404` if not found/not authorized, `409` if not a completed `Export`, `410 Gone` if older than `Hemou:Privacy:DsrExportMaxAgeHours` (default `24`). |

**Admin audit:** Whenever an `Admin` submits an `Export` or `Delete` for another `subjectId`, Hemou records `DataSubjectRequestActionedV1` in the transactional outbox, which is appended to `audit.audit_entries` (with PII redaction applied per `AuditOptions`).

## 2. Export Flow (`ExportUserDataCommand`)

1. Creates `DataSubjectRequest` (`identity.data_subject_requests`) with `Status = Completed` synchronously.
2. On `GET .../export` within `DsrExportMaxAgeHours`, per-context Dapper read ports (`IConversationDsrReadStore`, `IWorkflowDsrReadStore`, `IKnowledgeDsrReadStore`, `IAuditDsrReadStore`) gather:
   - Conversations, messages, and feedback owned/submitted by the subject.
   - Workflow runs and approval requests where the subject is requester, approver, or executor.
   - Knowledge documents and `IsPersonalData` extracted fields referencing the subject.
   - Audit entries where `actor_principal = subjectId`.

## 3. Delete Flow (`DeleteUserDataCommand`)

1. Creates `DataSubjectRequest` with `Status = InProgress` and enqueues `UserDataDeletionRequestedV1` into `hemou_meta.outbox_messages` in the **same transaction**.
2. Four idempotent (deduped via `hemou_meta.outbox_consumer_dedupe`) outbox consumers execute per context:

| Context | Action | Rationale |
| :--- | :--- | :--- |
| **Conversation** (`conversation`) | **DELETE** `conversation.message_feedback` for the subject and `conversation.conversations` owned by the subject (cascading to `messages` and `message_citations`). | User-generated Q&A data has no legal retention requirement. |
| **Workflow** (`workflow`) | **DELETE** non-evidential `workflow_runs` (`Running`, `WaitingForApproval`, `Cancelled`, `Failed` with no `Executed`/`Rejected` approvals). **PSEUDONYMIZE** actor fields (`requester_principal`, `approver_principal`, `executor_principal`) to `dsr-erased:<sha256-12>` on retained evidential runs/approvals. | Preserves FK integrity and audit/compliance evidence while removing direct identity. |
| **Knowledge + Retrieval** (`knowledge_retrieval`, X1) | **REDACT** in one transaction (`IDbSession`): `IsPersonalData` fields (`drawn_by`, `checked_by`, `approved_by`, `inspector_name`, plus all `IDocumentTypeRegistry` `IsPersonalData` fields) matching `subjectId` or any `SubjectAliases` (case-insensitive, `>= 3` chars) in `knowledge.extracted_fields`, `knowledge.documents.metadata`, and `retrieval.document_metadata.metadata` → `[REDACTED]`; matching references in `retrieval.chunks.content` → `[REDACTED]` (automatically updating `tsv`); principal fields (`corrected_by`, `reviewer`, `created_by`, `acl_overridden_by`, `allowed_principals`) → `dsr-erased:<sha256-12>`. **RETAIN** original blobs in `knowledge.blobs` and the blob store. `AuditOutboxConsumer` strips `SubjectAliases` from `UserDataDeletionRequestedV1` before storing audit payloads. | Engineering source documents are retained under corporate record-keeping policy (`docs/compliance/data-retention-policy.md`); derived metadata and search indexes no longer surface the subject. |
| **Audit** (`audit`) | Under `pg_advisory_xact_lock(AuditOutboxConsumer.ChainAdvisoryLockKey)`: **DELETE** `audit.audit_payloads` where the subject is actor/subject, then **APPEND** `AuditPayloadTombstoned` (`ReasonCode` from `Hemou:Privacy:AuditTombstoneReasonCode` default `gdpr-erasure`, `PayloadsRemoved`, `RequestId` — zero PII) via `AuditEntry.AppendNext(...)`. | `audit.audit_entries` envelopes are append-only and never deleted. `VerifyAuditChainQuery` remains valid (`ValidPayloadExpired`: `"chain valid; payload expired/unavailable"`). |

3. Each consumer records its step via `IDataSubjectDeletionStepTracker`. Once all 4 steps (`conversation`, `workflow`, `knowledge_retrieval`, `audit`) are recorded, the DSR transitions to `Completed` and emits `DataSubjectDeletionCompletedV1`.

## 4. 30-Day SLA & Operations

- **GDPR Art. 12(3) SLA:** Requests must be fulfilled within **30 calendar days**. Hemou executes exports synchronously and deletions asynchronously via `OutboxDispatcherService` (typically seconds).
- **Monitoring:** Watch `OutboxDispatcherService` dead-lettered messages (`hemou_meta.outbox_messages WHERE error LIKE 'DEAD_LETTER:%'`) and any DSR stuck in `InProgress` for > 1 hour.
- **Verification:** Run `GET /api/audit/verify` after any deletion batch to confirm the hash chain reports `Valid` or `ValidPayloadExpired` (never `Tampered` / `Invalid`).

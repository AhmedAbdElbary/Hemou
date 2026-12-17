# ADR 0010: Transactional Outbox, Hash-Chained Audit, and Observability/Evaluation Contracts

- **Status:** Accepted
- **Date:** 2026-12-01
- **Milestone:** M6 (`v0.7.0`)

## Context

Hemou requires an enterprise-grade, tamper-evident audit trail (`FR-AUD-1`–`FR-AUD-3`), PII redaction and payload retention (`NFR-PRIV-1`), distributed OpenTelemetry observability (`NFR-OBS-1`), and an automated evaluation suite (`FR-EVAL-1`–`FR-EVAL-3`).

## Decisions

### 1. Transactional Outbox with `OutboxUnitOfWorkDecorator` and Advisory-Locked Chain Append
- **Producer atomicity:** Integration events (`ChatTurnCompletedV1`, `RetrievalReferencesLoggedV1`, `ReadToolInvokedV1`, `WriteToolExecutedV1`, `ApprovalDecisionAuditedV1`, `AdminChangeAuditedV1`, `MetadataCorrectionAppliedV1`) carry IDs, references, and hashes only (never raw prompts or document bodies). `OutboxUnitOfWorkDecorator` flushes buffered events to `hemou_meta.outbox_messages` on the **same `NpgsqlTransaction` before `CommitAsync`**. Non-transactional paths (such as `InvokeReadToolHandler`) persist directly via `PersistImmediateAsync`.
- **At-least-once dispatch & idempotency:** `OutboxDispatcherService` claims batches via `FOR UPDATE SKIP LOCKED` with a `claim_token` / `claimed_until` lease and dead-letters messages (`DEAD_LETTER:`) when `attempt_count` reaches `MaxRetryAttempts`. `AuditOutboxConsumer` acquires `pg_advisory_xact_lock`, inserts `(consumer_name, event_id)` into `hemou_meta.outbox_consumer_dedupe ON CONFLICT DO NOTHING`, appends the audit entry, and commits **before** the dispatcher acknowledges `processed_at`.
- **Sequence allocation deviation (`head + 1` vs `BIGSERIAL`):** `audit.audit_entries.sequence_number` is assigned explicitly as `head + 1` under `pg_advisory_xact_lock` rather than using PostgreSQL `BIGSERIAL`. A `BIGSERIAL` sequence can leave gaps on rolled-back transactions, which would make sequence contiguity checks unable to distinguish a rollback gap from a deleted row. Explicit `head + 1` guarantees strictly contiguous sequence numbers `0..N` from a fixed genesis row (`sequence_number = 0`).
- **Canonical hash coverage:** `AuditCanonicalSerializer` v1 computes SHA-256 over length-prefixed UTF-8 fields: `chain_version`, `sequence_number`, `id`, `occurred_at` (truncated to UTC microseconds to match `timestamptz`), `actor_principal`, `action_type`, `correlation_id`, `resource_id`, `source_event_id` (null encoded as `"\0"`), `payload_digest` (canonicalized JSON SHA-256), and `prev_hash`.
- **Append-only triggers:** `BEFORE UPDATE OR DELETE` (row-level) and `BEFORE TRUNCATE` (statement-level) triggers on `audit.audit_entries` raise an exception unconditionally.

### 2. Payload Separation and Retention
- Permitted, PII-redacted payloads (`RegexAndFieldPiiRedactor` using M2 `IsPersonalData` fields + `Hemou:Audit:PiiPatterns`) are stored in `audit.audit_payloads` rather than `audit.audit_entries`.
- `AuditRetentionWorker` deletes expired `audit.audit_payloads` rows and appends a `RetentionPayloadPurged` audit entry under the same advisory lock.
- `AuditChainVerifier` reports `"chain valid; payload expired/unavailable"` (`ValidPayloadExpired`) when payloads have been purged while still verifying every surviving payload against its stored `payload_digest`.

### 3. OpenTelemetry GenAI Semantic Conventions Pin
- `IChatClient` and `IEmbeddingGenerator` are instrumented via `Microsoft.Extensions.AI` `11.0.1` (`UseOpenTelemetry()`), emitting the **OpenTelemetry GenAI Semantic Conventions `v1.36.0` (experimental)** on source `Experimental.Microsoft.Extensions.AI`.
- `Hemou:Observability:CaptureGenAiContent` defaults to `false`, and `SensitiveDataScrubbingProcessor` scrubs `Authorization`, cookies, and JWT-looking values from spans.

### 4. Evaluation Honesty (`Unmeasured` and `Diagnostic`)
- `MetricOutcome` explicitly distinguishes `Passed`, `Failed`, `Unmeasured`, and `Diagnostic`.
- Unmeasured LLM/runtime metrics (e.g., `faithfulness`, `relevance`, `cpu_p95_ttft_seconds`, `token_cost` during deterministic CI `Smoke` mode) are reported as `Unmeasured` with `null` value and can **never** be reported as `Passed` (`MetricValue` enforces this invariant).
- `llama3.2:3b` LLM-as-judge scores in `Full` mode are marked `Diagnostic` until calibrated against human-labelled samples.

### 5. Permissive Dependency License Policy
- All new M6 NuGet packages (`OpenTelemetry.*` `1.21.0`) are `Apache-2.0` (`OpenTelemetry.Api 1.18.0` resolves transitively in Infrastructure/tests).
- Inherited permissive licenses in NuGet (`PostgreSQL` for `Npgsql`) and `web/package-lock.json` (`BlueOak-1.0.0`, `MIT-0`, `CC0-1.0`, `CC-BY-3.0`, `CC-BY-4.0`; zero AGPL/commercial) are approved alongside `MIT`, `Apache-2.0`, `BSD`, and `ISC` (recorded as `M6-A5`).

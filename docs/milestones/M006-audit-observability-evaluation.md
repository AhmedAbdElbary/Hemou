# M6: Audit, Observability, and Evaluation

---

## 1. Target

- **Goal and business value:** Deliver enterprise governance, end-to-end observability, and measurable AI quality: an append-only, tamper-evident hash-chained audit log backed by a transactional outbox; PII redaction and retention policies (covering M2-tagged personal-data fields); full OpenTelemetry traces/metrics/logs; user feedback capture; and an automated ≥50-question evaluation suite with a trend dashboard and CI smoke gate.
- **User stories covered:** Supports **US-5** (complete tamper-evident audit trail for change-request workflows). Observability, privacy, and evaluation trace directly to their own requirements (`NFR-OBS-1`, `NFR-PRIV-1`, `FR-AUD-1`–`FR-AUD-3`, `FR-EVAL-1`–`FR-EVAL-3`) — **US-6** belongs strictly to adding formats or document types through configuration and re-processing (M2/M7).
- **Release tag:** `v0.7.0`
- **In-scope PRD requirement IDs (primary owner — 9 IDs):**
  - Audit: `FR-AUD-1`, `FR-AUD-2`, `FR-AUD-3`
  - Evaluation: `FR-EVAL-1`, `FR-EVAL-2`, `FR-EVAL-3`
  - Conversation feedback: `FR-CHAT-5`
  - Privacy & Observability: `NFR-PRIV-1`, `NFR-OBS-1`
- **Explicit extensions of earlier PRD IDs:**
  - `PG-4`, `QA-4`: extends the M1 GitHub Actions CI workflow with an automated evaluation smoke test that fails PRs on quality regression.
  - `FR-DI-2` (M2): applies `NFR-PRIV-1` PII redaction policies to metadata fields tagged with the personal-data flag in M2 (e.g. `drawn_by`, `checked_by`, `approved_by`, certificate inspector names) in logs and exports.
- **Explicitly out of scope:**
  - Full Admin UI for connectors/sources/index settings (M7 `FR-ADM-1`)
  - Security hardening (OWASP ASVS L2 headers, rate limiting, prompt-injection classifier) and load/chaos testing (M7)
  - Track B code/API evaluation datasets (extended in M8–M10)

---

## 2. Entry criteria and dependencies

| Dependency | Requirement |
| :--- | :--- |
| Earlier milestones | M5 (`v0.6.0`) merged on `develop`: full chat, citations, tools, workflows, and approvals emitting structured domain/integration events |
| Observability stack | OpenTelemetry SDK (.NET + browser correlation header propagation) + Docker Compose profile with OTel Collector and Aspire Dashboard (or Grafana/Tempo/Prometheus) |
| Synthetic corpus & ground truth | M2 synthetic corpus (`samples/knowledge/` + generator manifest) available so the ≥50-question golden dataset is reproducible and license-clean |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 + DDD rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Database migrations for transactional outbox, consumer dedupe, payload-separated hash-chained audit, feedback & evaluation | `src/Hemou.Infrastructure/Persistence/Migrations/` | DbUp migrations adding tables: `outbox_messages` (id, stable event_id, occurred_at, event_type, schema_version, payload_json, claim_token, claimed_until, attempt_count, processed_at, error), `outbox_consumer_dedupe` (unique `(consumer_name, event_id)` committed atomically with consumer effects), `audit_entries` (sequence_number BIGSERIAL, id, occurred_at, actor_principal, action_type, correlation_id, resource_id, `payload_digest`, `prev_hash`, `entry_hash`, `chain_version`, fixed genesis entry; append-only DB role/trigger blocking row updates or deletions), **`audit_payloads`** (separate table holding permitted, redacted payloads keyed by `audit_entry_id`, expires_at — raw prompts and document bodies are NEVER default payloads; store references instead), `message_feedback` (message_id, user_principal, rating, reason_tag, comment, created_at), `eval_runs` (id, run_at, model_name, prompt_version, index_version, metrics_json, status), `eval_results` (eval_run_id, question_id, metrics_json, passed) | — | Testcontainers migration test verifying DB trigger/permissions reject updates or deletions on `audit_entries`, fixed genesis row exists, and unique `(consumer_name, event_id)` constraint works | Within budget (2–3 migration files) |
| **C2** | `Audit` context + Transactional Outbox + PII redaction & payload-separated retention (`FR-AUD-1`, `FR-AUD-3`, `NFR-PRIV-1`) | `src/Hemou.Domain/Audit/`, `src/Hemou.Application/Audit/`, `src/Hemou.Infrastructure/Audit/`, `src/Hemou.Infrastructure/Outbox/` | Domain: `AuditEntry` aggregate root (immutable; fixed genesis entry; versioned canonical serialization; `ChainHash` SHA-256 covering EVERY integrity-relevant field: sequence, timestamp, type, actor, payload digest, previous hash), `AuditChainVerifier` domain service (reports `"chain valid; payload expired/unavailable"` when a payload was purged by retention, verifies every surviving payload matches its stored `payload_digest`, detects tampering with any metadata or payload), `IAuditEntryRepository` (append-only); Application: `IPiiRedactor` port (field-aware redaction using M2 PII tags on answers, logs, and exports; questions audited by reference; raw prompts and document bodies never default payloads), versioned integration event contracts mapped from EVERY `FR-AUD-1` action (`ChatTurnCompletedV1`, `RetrievalReferencesLoggedV1`, `ReadToolInvokedV1`, `WriteToolExecutedV1`, `ApprovalDecisionAuditedV1`, `AdminChangeAuditedV1`, `MetadataCorrectionAppliedV1` — never passing domain events across context boundaries), `VerifyAuditChainQuery`, `ListAuditEntriesQuery`, `ExportAuditEntriesQuery` (Dapper read side); Infrastructure: `OutboxUnitOfWorkDecorator` (persists integration events with stable `event_id` in the same DB transaction), `OutboxDispatcherService` (at-least-once dispatch with recoverable claims and retries; consumer writes unique `(consumer_name, event_id)` dedupe record atomically with its effects; transaction-scoped advisory lock held across reading chain head, allocating sequence, hashing, inserting, and committing), `RegexAndFieldPiiRedactor`, `AuditRetentionWorker` (deletes expired rows from `audit_payloads` and appends a `RetentionPayloadPurged` audit entry without touching `audit_entries`) | `Hemou:Audit:{RetentionDays, PayloadRetentionDays, EnablePiiRedaction, PiiPatterns}`; `Hemou:Outbox:{PollIntervalMs, BatchSize, ClaimLeaseSeconds, MaxRetryAttempts}` | Domain unit tests for versioned canonical hashing, metadata tampering, and payload-digest mismatch; Testcontainers tests: concurrent writers under transaction-scoped lock produce linear unbroken chain; outbox crash tests on **both sides of acknowledgement** (crash before consumer commit retries cleanly; crash after consumer commit before outbox ack is deduplicated idempotently); retention expiry deletes `audit_payloads`, appends retention event, and verifier reports `"chain valid; payload expired/unavailable"`; sentinel-content tests verifying zero document content or unredacted PII in logs, traces, exceptions, and responses | **Flag (>5 files / >200 lines):** `Audit` aggregate + payload separation + outbox with claims/dedupe + PII redactor + retention worker |
| **C3** | Audit API endpoints (Admin-authorized) & user feedback capture (`FR-AUD-2`, `FR-CHAT-5`) | `src/Hemou.Domain/Conversation/`, `src/Hemou.Application/Conversation/`, `src/Hemou.Api/Endpoints/` | `Conversation`: `Feedback` VO (`ThumbsUp`/`ThumbsDown`, optional `ReasonTag`, optional note) via `SubmitFeedbackCommand`; API endpoints: `POST /api/chat/messages/{id}/feedback`, `GET /api/audit` (filter by user, date range, tool, action type), `GET /api/audit/export` (`format=csv\|json`, field-aware PII-redacted), `GET /api/audit/verify` (runs `AuditChainVerifier`). **Role decision:** `Admin` can always read, export, and verify the audit log; `Auditor` is dropped from the v1 role catalogue (avoiding unseeded role drift from `FR-ID-2`; if an auditor-only role is added later, it must be added to `FR-ID-2` and seeded in Keycloak). | — | API tests: `Admin` allowed on `/api/audit`, `/api/audit/export`, `/api/audit/verify`; all non-`Admin` roles (`Reader`, `Engineer`, `DocumentController`, `Approver`) denied with `403`; CSV/JSON export applies field-aware PII redaction; feedback persists and rejects invalid ratings | Within budget (4–5 prod files) |
| **C4** | OpenTelemetry GenAI & distributed tracing instrumentation (`NFR-OBS-1`, `NFR-PRIV-1`) | `src/Hemou.Api/`, `src/Hemou.Infrastructure/Observability/`, `docker-compose.yml` | OTel tracing, metrics, and structured logging across ASP.NET Core, `Npgsql`, `HttpClient` (Ollama & Mock Internal API), Mediator pipeline (`ObservabilityPipelineBehavior`), and pinned **OpenTelemetry GenAI semantic conventions** (development stage, version pinned in ADR) recording operation, provider, model, input/output tokens, duration, and streaming timing (**content/prompt capture strictly OFF by default**; telemetry never captures document content); W3C `traceparent` / correlation ID propagation; optional `observability` Docker Compose profile (OTel Collector + Aspire Dashboard — permissive Apache-2.0/MIT only) | `Hemou:Observability:{OtlpEndpoint, ServiceName, EnableConsoleExporter, SampleRatio, CaptureGenAiContent (default false)}` | Integration test verifying emitted GenAI telemetry attributes (operation, provider, model, tokens, duration, streaming timing), correlation IDs across chat → retrieval → tool call, and sentinel-content test proving zero document content or prompt text in traces/logs/exceptions | Within budget (4–5 prod files) |
| **C5** | Versioned golden dataset & `Evaluation` context + runner (`FR-EVAL-1`, `FR-EVAL-2`) | `src/Hemou.Domain/Evaluation/`, `src/Hemou.Application/Evaluation/`, `src/Hemou.Infrastructure/Evaluation/`, `eval/` | Versioned labelled dataset (`eval/golden-dataset.json`: ≥50 curated questions with expected doc/chunk IDs, expected citations, abstention labels, and expected structured fields spanning US-1–US-5, revisions, abstention, and ACL cases); Domain: `EvalRun` aggregate root (`EvalResult` entities, `EvalMetrics` defining exact formulas for EVERY `FR-EVAL-2` metric: **faithfulness** [PRD §1.5 ≥0.85], **relevance**, **context precision/recall**, **citation precision** [PRD §1.5 ≥0.90], **recall@10** [PRD §1.5 ≥0.85], **field accuracy** reusing M2 benchmark [PRD §1.5 ≥95%], **unauthorized results** [0], **CPU p95 TTFT** [<8s], **re-ingest unchanged embedding calls** [0], **latency**, **token cost**, plus separate project-decision thresholds for **MRR** and **abstention accuracy**; unmeasured metrics reported explicitly as `"unmeasured"`, NEVER `"passed"`), `IEvalRunRepository`; Application: `RunEvaluationCommand`, `ListEvalRunsQuery`, `CompareEvalRunsQuery`; Infrastructure: `EfEvalRunRepository`, `EvaluationRunner` (deterministic PR smoke mode using frozen corpus + frozen embeddings/fixtures; full generation & judging mode running locally/nightly sequentially with `llama3.2:3b` within 4096 tokens, where LLM judge scores are marked **diagnostic** until calibrated against human-labelled samples) | `Hemou:Evaluation:{DatasetPath, DatasetVersion, RetrievalTopK (10), MinFaithfulness (0.85), MinCitationPrecision (0.90), MinRecallAt10 (0.85), MinFieldAccuracy (0.95), MaxCpuP95TtftSeconds (8), MinMrr, MinAbstentionAccuracy}` | Unit tests for every metric calculation and `"unmeasured"` vs `"passed"` reporting; integration smoke test running deterministic subset against Testcontainers Postgres | **Flag (>5 files / >200 lines):** `Evaluation` domain/application/infra + versioned ≥50-question golden dataset |
| **C6** | Angular Audit Viewer, Eval Dashboard & Chat Feedback buttons (`FR-AUD-2`, `FR-EVAL-3`, `FR-CHAT-5`) | `web/src/app/features/audit/`, `web/src/app/features/evaluation/`, `web/src/app/features/chat/` | `FeedbackButtonsComponent` (thumbs up/down + reason tag popover on assistant messages), `AuditViewerComponent` (`Admin`-gated; filters by user, date, tool, action; chain-integrity badge including `"chain valid; payload expired/unavailable"`; CSV/JSON export), `EvalDashboardComponent` (run history table, metric trend comparison distinguishing measured vs `"unmeasured"` and diagnostic judge scores, regression highlights) | — | Angular unit tests + Playwright e2e smoke test (submit feedback, view & export audit log as `Admin`, inspect eval run comparison) | **Flag (>5 files / >200 lines):** 3 Angular feature views |
| **C7** | Deterministic CI evaluation smoke gate (`PG-4`, `QA-4`), ADR & docs | `.github/workflows/ci.yml`, `docs/`, `README.md` | Extend GitHub Actions CI with **deterministic PR smoke tests** (recall@10, MRR, labelled context precision/recall, citation-reference checks, abstention fixtures, M2 field accuracy benchmark — using frozen corpus + frozen embeddings/fixtures; unmeasured generation/judge metrics reported as `"unmeasured"`, never `"passed"`; no unmeasured runtime promises); ADR `0010-transactional-outbox-and-hash-chained-audit.md` (including pinned OTel GenAI semconv version); updated `docs/configuration.md`, `docs/security.md`, `README.md` | — | CI green with deterministic eval smoke job + `Hemou.Architecture.Tests` | Within budget (docs + CI) |

---

## 4. Domain design

| Aspect | M6 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `Audit` (new full context), `Evaluation` (new full context), `Conversation` (feedback on `Message`), Cross-cutting Infrastructure (`Outbox`, `Observability`) |
| **Aggregates & invariants** | **`AuditEntry`** (`Audit`): immutable once created; sequential `ChainHash` derived from `prev_hash` + canonical payload; cannot be mutated or deleted.<br/>**`EvalRun`** (`Evaluation`): owns `EvalResult` items and `EvalMetrics`; once finalized (`Completed`), metrics are immutable; raises `EvalRegressionDetected` when any metric drops below configured threshold or baseline.<br/>**`Conversation`** (`Conversation`): `Message` accepts user `Feedback` only on assistant messages belonging to that conversation. |
| **Value objects** | `AuditEntryId`, `ChainHash`, `RedactionPolicy`, `EvalRunId`, `EvalMetrics`, `EvalBaseline`, `Feedback` (`Rating`, `ReasonTag`). |
| **Domain & integration events** | Domain events: `AuditEntryAppended`, `RetentionPayloadPurged`, `EvalRunCompleted`, `EvalRegressionDetected`. Versioned integration events consumed by `Audit` via transactional outbox (never passing domain events across context boundaries): `ChatTurnCompletedV1`, `RetrievalReferencesLoggedV1`, `ReadToolInvokedV1`, `WriteToolExecutedV1`, `ApprovalDecisionAuditedV1`, `AdminChangeAuditedV1`, `MetadataCorrectionAppliedV1`. |
| **Commands / Queries (Mediator)** | Commands: `SubmitFeedbackCommand`, `RunEvaluationCommand`. Queries (Dapper read side): `ListAuditEntriesQuery`, `ExportAuditEntriesQuery`, `VerifyAuditChainQuery`, `ListEvalRunsQuery`, `CompareEvalRunsQuery`. |
| **Repositories (EF Core write)** | `IAuditEntryRepository` (append-only), `IEvalRunRepository`. |
| **Context boundary rules** | `Audit` never references `Conversation`, `Workflow`, or `Knowledge` Domain types—it consumes versioned integration-event payloads via the transactional outbox. `Evaluation` queries retrieval/chat through Application contracts only. Enforced by `Hemou.Architecture.Tests`. |

---

## 5. Workflow

### (a) M6 Runtime Flow

```mermaid
flowchart LR
    subgraph Producers[Conversation / Workflow / Knowledge / Identity]
        AGG[Aggregate Mutation + Integration Event]
    end
    AGG -->|Same DB Transaction| TX[(Postgres: Aggregate Tables + outbox_messages)]
    TX --> DISP[OutboxDispatcherService]
    DISP --> PII[IPiiRedactor: patterns + M2 personal-data fields]
    PII --> HASH[AuditEntry: SHA-256 prev_hash + payload]
    HASH --> AUD[(audit_entries: append-only)]
    AUD --> VIEW[Audit Viewer UI + CSV/JSON Export + Chain Verifier]

    subgraph Eval[Evaluation & Observability]
        GD[Golden Dataset >=50 Qs] --> RUN[EvaluationRunner + M2 MetadataAccuracyBenchmark]
        RUN --> EDB[(eval_runs / eval_results)]
        EDB --> DASH[Eval Dashboard UI + CI Smoke Gate]
        OTEL[OpenTelemetry SDK] --> COL[OTel Collector / Aspire Dashboard]
    end
```

### (b) Delivery Workflow

```mermaid
flowchart LR
    T[Teacher explains concepts] --> L[Learner hands M6 spec to Implementing Agent]
    L --> B[Agent works on feature/m6-audit-observability-eval]
    B --> R[Review session]
    R --> F[Fixes applied]
    F --> PR[PR to develop]
    PR --> TAG[Release tag v0.7.0]
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Learns transactional outbox, hash-chained tamper-evident logs, PII redaction, OpenTelemetry, and RAG evaluation metrics (`Recall@k`, `MRR`, groundedness); drives C1–C7 |
| **Teacher / Coordinator** | Explains outbox guarantees vs in-process event dispatch and deterministic CI eval gating; audits M6 deliverables |
| **Implementing agent** | Implements C1–C7 on `feature/m6-audit-observability-eval` with unit, Testcontainers, and CI eval smoke tests |
| **Reviewer** | Audits outbox atomicity, append-only DB enforcement, PII redaction completeness, OTel secret-free telemetry, and CI eval determinism |

---

## 6. Acceptance criteria

| AC ID | Given / When / Then | PRD IDs | Verification |
| :--- | :--- | :--- | :--- |
| **AC-M6-1** | **Given** every `FR-AUD-1` action (chat turn, retrieval references, read tool, write tool, approval decision, admin change, metadata correction) emitting a versioned integration contract into the outbox, **When** `OutboxDispatcherService` processes events (including under concurrent writers and simulated crashes on **both sides of acknowledgement**), **Then** each event is deduplicated atomically via `(consumer_name, event_id)`, an immutable `AuditEntry` (covering sequence, timestamp, type, actor, payload digest, previous hash under a transaction-scoped lock from a fixed genesis entry) is appended with its permitted redacted payload in `audit_payloads`, database-level append-only controls reject row modifications or deletions, and tampering with any metadata field or surviving payload causes `VerifyAuditChainQuery` to fail. | `FR-AUD-1` | Integration (Testcontainers — concurrency, crash & tamper) |
| **AC-M6-2** | **Given** an `Admin` user vs non-`Admin` roles (`Reader`, `Engineer`, `DocumentController`, `Approver`) accessing `/api/audit`, `/api/audit/export`, and `/api/audit/verify`, **When** filtering by user, date range, tool, or action type and exporting CSV/JSON, **Then** `Admin` succeeds with field-aware PII redaction applied to exports, and all non-`Admin` roles receive HTTP `403`. | `FR-AUD-2` | API (security), Angular unit, e2e (Playwright) |
| **AC-M6-3** | **Given** configured PII patterns, M2 personal-data tagged fields, a retention window, and sentinel document/prompt content, **When** entries are written, exported, queried, logged, traced, or aged past payload retention, **Then** raw prompts and document bodies are never stored as default payloads (questions are audited by reference), sentinel content never appears in logs, traces, exceptions, or responses, field-aware redaction applies to answers and exports, and retention expiry deletes only `audit_payloads` rows, appends a retention event, and `VerifyAuditChainQuery` reports `"chain valid; payload expired/unavailable"` while still validating every surviving payload against its digest. | `FR-AUD-3`, `NFR-PRIV-1` | Unit, integration (Testcontainers — privacy & retention) |
| **AC-M6-4** | **Given** an assistant answer in chat, **When** the user clicks thumbs up or down with an optional reason tag, **Then** the `Feedback` value object is persisted on that message and linked for evaluation review. | `FR-CHAT-5` | API, Angular unit |
| **AC-M6-5** | **Given** the versioned ≥50-question labelled dataset in `eval/golden-dataset.json`, **When** (a) deterministic PR smoke tests run in CI using frozen corpus and frozen embeddings/fixtures, or (b) full generation and judging runs locally/nightly sequentially with `llama3.2:3b` within 4096 tokens, **Then** every `FR-EVAL-2` metric is computed against its PRD §1.5 threshold (faithfulness ≥0.85, citation precision ≥0.90, recall@10 ≥0.85, field accuracy ≥95%, unauthorized results 0, CPU p95 TTFT <8s, re-ingest unchanged embedding calls 0, plus MRR and abstention thresholds), unmeasured metrics in smoke mode are reported explicitly as `"unmeasured"` (never `"passed"`), LLM judge scores are labelled diagnostic until calibrated against human-labelled samples, and PR CI fails on regression. | `FR-EVAL-1`, `FR-EVAL-2`, `PG-4`, `QA-4` | Eval, integration, CI |
| **AC-M6-6** | **Given** two or more completed `EvalRun`s with different model, prompt, or index versions, **When** opened in the Angular Evaluation Dashboard, **Then** metric trends, measured vs `"unmeasured"` indicators, diagnostic judge labels, and per-metric deltas/regressions are displayed clearly. | `FR-EVAL-3` | API, Angular unit, demo |
| **AC-M6-7** | **Given** an end-to-end chat + retrieval + tool request, **When** inspected via automated OTel telemetry tests and the Aspire Dashboard, **Then** a single correlated trace spans API, Postgres, Ollama, and Mock Internal API, pinned OpenTelemetry GenAI semantic-convention attributes (operation, provider, model, input/output tokens, duration, streaming timing) are emitted with content capture OFF, zero secrets/JWTs/document content appear in telemetry, and `Hemou.Architecture.Tests` passes. | `NFR-OBS-1`, `NFR-PRIV-1`, `NFR-MAINT-1` | Integration (OTel telemetry test), manual, architecture tests |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Writing `AuditEntry` outside the business transaction (in-process fire-and-forget) | Crash between commit and audit insert leaves unaudited write actions | Persist integration events to `outbox_messages` inside the same DB transaction (`OutboxUnitOfWorkDecorator`) |
| Concurrent outbox workers computing `prev_hash` simultaneously | Forked or broken hash chain | Serialize hash-chain appends via Postgres advisory lock inside `OutboxDispatcherService` |
| Deleting/mutating `audit_entries` during retention cleanup and breaking the hash chain | Audit verification falsely flags legitimate retention as tampering | Hash canonical payload metadata + separate payload hash or store tombstoned redaction markers verified by `AuditChainVerifier` |
| Emitting raw prompts, JWTs, or PII in OTel trace tags or structured logs | Secret and PII leakage into observability backends | Scrub headers/secrets in OTel processors and pass log payloads through `IPiiRedactor` |
| Running non-deterministic LLM-as-judge calls in GitHub Actions PR CI without local Ollama | Flaky or broken CI builds | CI smoke gate runs deterministic retrieval (`Recall@k`, `MRR`) + M2 `MetadataAccuracyBenchmark` + fixture-based citation/abstention checks; full LLM groundedness runs locally/nightly |

---

## 8. Demo script and portfolio artifacts

- **Demo script:**
  1. Run a US-5 change request and submit thumbs-up/down feedback on a chat answer.
  2. Open **Audit Viewer** as `Auditor` → filter by user & tool → click **Verify Chain** (green) → export redacted JSON/CSV.
  3. Open **Aspire Dashboard** → inspect a single distributed trace spanning Angular → Hemou.Api → Postgres → Ollama → Mock Internal API.
  4. Run the evaluation suite (`eval/`) → open **Evaluation Dashboard** to compare two runs side by side.
- **Portfolio artifacts:**
  - Screenshots of Audit Viewer (with verified chain badge), Aspire Dashboard trace, and Evaluation Dashboard trend view.
  - Updated `README.md`, `docs/configuration.md`, `docs/security.md`, `docs/adr/0010-transactional-outbox-and-hash-chained-audit.md`.

---

## 9. Risks and open questions

- **Resolved design decisions:**
  - **Retention vs hash-chain immutability:** `audit_entries` is strictly immutable and holds the event envelope plus `payload_digest`; permitted redacted payloads live in a separate `audit_payloads` table. Expiry deletes rows from `audit_payloads` and appends a retention event; verification reports `"chain valid; payload expired/unavailable"` and verifies all surviving payloads against their digests.
  - **Audit access roles:** `Admin` always has read, export, and verify access to the audit log; a separate `Auditor` role is not introduced in v1 (avoiding unseeded drift from `FR-ID-2`).
  - **CI evaluation split:** Deterministic PR smoke tests (recall@10, MRR, labelled context precision/recall, citation-reference checks, abstention fixtures, M2 benchmark on frozen corpus/embeddings) gate PRs; full generation and judging runs locally/nightly sequentially on `llama3.2:3b` within 4096 tokens, with judge scores treated as diagnostic until calibrated against human-labelled samples and unmeasured metrics reported explicitly as `"unmeasured"`.
- **LLM-as-judge calibration:** Human calibration of judge scores against a labelled sample subset should be performed before treating automated judge scores as a hard release gate.

---

## 10. Effort estimate

- **Estimated effort:** 24–32 hours (~3–4 weeks at 6–10 hours/week).
- **Expected file count:** ~32–42 production files (`Audit` context, transactional outbox, PII redactor, OTel setup, `Evaluation` context + runner, 3 Angular views) and ~18–22 test files + `eval/golden-dataset.json`.

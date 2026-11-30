# M6: Audit, Observability, and Evaluation

---

## 1. Target

- **Goal and business value:** Deliver enterprise governance, end-to-end observability, and measurable AI quality: an append-only, tamper-evident hash-chained audit log backed by a transactional outbox; PII redaction and retention policies (covering M2-tagged personal-data fields); full OpenTelemetry traces/metrics/logs; user feedback capture; and an automated ≥50-question evaluation suite with a trend dashboard and CI smoke gate.
- **User stories covered:** Supports **US-5** (complete tamper-evident audit trail for change-request workflows) and **US-6** (operational visibility via audit viewer and evaluation dashboard).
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
| **C1** | Database migrations for transactional outbox, hash-chained audit, feedback & evaluation | `src/Hemou.Infrastructure/Persistence/Migrations/` | DbUp migrations adding tables: `outbox_messages` (id, occurred_at, event_type, payload_json, processed_at, error), `audit_entries` (sequence_number BIGSERIAL, id, occurred_at, actor_principal, action_type, correlation_id, resource_id, payload_json, `prev_hash`, `entry_hash`; append-only DB role/trigger blocking `UPDATE`/`DELETE`), `message_feedback` (message_id, user_principal, rating, reason_tag, comment, created_at), `eval_runs` (id, run_at, model_name, prompt_version, index_version, metrics_json, status), `eval_results` (eval_run_id, question_id, metrics_json, passed) | — | Testcontainers migration test verifying DB trigger/permissions reject `UPDATE` or `DELETE` on `audit_entries` | Within budget (2–3 migration files) |
| **C2** | `Audit` context + Transactional Outbox + PII redaction & retention (`FR-AUD-1`, `FR-AUD-3`, `NFR-PRIV-1`) | `src/Hemou.Domain/Audit/`, `src/Hemou.Application/Audit/`, `src/Hemou.Infrastructure/Audit/`, `src/Hemou.Infrastructure/Outbox/` | Domain: `AuditEntry` aggregate root (immutable; `ChainHash` SHA-256 of canonical payload + `prev_hash`), `AuditChainVerifier` domain service, `IAuditEntryRepository` (append-only); Application: `IPiiRedactor` port (redacts regex/pattern PII plus M2 personal-data tagged fields), `VerifyAuditChainQuery`, `ListAuditEntriesQuery`, `ExportAuditEntriesQuery` (Dapper read side); Infrastructure: `OutboxUnitOfWorkDecorator` (persists integration events into `outbox_messages` inside the same DB transaction as aggregate commits), `OutboxDispatcherService` (appends `AuditEntry` sequentially under advisory lock to keep hash chain linear), `RegexAndFieldPiiRedactor`, `AuditRetentionWorker` (redacts/purges expired prompt payloads per retention policy while preserving hash-chain verification markers) | `Hemou:Audit:{RetentionDays, RedactPromptsAfterDays, EnablePiiRedaction, PiiPatterns}`; `Hemou:Outbox:{PollIntervalMs, BatchSize}` | Domain unit tests for hash-chain tamper detection; Testcontainers integration test proving failed transaction writes zero outbox/audit rows, committed workflow/chat writes exact audit entry, tampering 1 byte breaks `AuditChainVerifier`, and PII fields are redacted | **Flag (>5 files / >200 lines):** `Audit` aggregate + outbox + PII redactor + retention worker |
| **C3** | Audit API endpoints & user feedback capture (`FR-AUD-2`, `FR-CHAT-5`) | `src/Hemou.Domain/Conversation/`, `src/Hemou.Application/Conversation/`, `src/Hemou.Api/Endpoints/` | `Conversation`: `Feedback` value object (`ThumbsUp`/`ThumbsDown`, optional `ReasonTag`, optional note) attached via `SubmitFeedbackCommand`; API endpoints: `POST /api/chat/messages/{id}/feedback`, `GET /api/audit` (filter by user, date range, tool, action type; `Auditor`/`Admin` policy), `GET /api/audit/export` (`format=csv\|json`, PII-redacted per policy), `GET /api/audit/verify` (runs `AuditChainVerifier`) | — | API tests: non-`Auditor` gets 403 on `/api/audit`; CSV/JSON export applies PII redaction; feedback persists and rejects invalid ratings | Within budget (4–5 prod files) |
| **C4** | OpenTelemetry instrumentation & Docker Compose observability (`NFR-OBS-1`) | `src/Hemou.Api/`, `src/Hemou.Infrastructure/Observability/`, `docker-compose.yml` | OTel tracing, metrics, and structured logging across ASP.NET Core, `Npgsql`, `HttpClient` (Ollama & Mock Internal API), Mediator pipeline (`ObservabilityPipelineBehavior`), and custom Hemou meters (chat latency, retrieval latency, token throughput, approval wait time, outbox lag); W3C `traceparent` / correlation ID propagation; optional `observability` Docker Compose profile (OTel Collector + Aspire Dashboard) | `Hemou:Observability:{OtlpEndpoint, ServiceName, EnableConsoleExporter, SampleRatio}` | Integration test verifying custom OTel activities & correlation IDs emitted across chat → retrieval → tool call | Within budget (4–5 prod files) |
| **C5** | Golden dataset & `Evaluation` context + runner (`FR-EVAL-1`, `FR-EVAL-2`) | `src/Hemou.Domain/Evaluation/`, `src/Hemou.Application/Evaluation/`, `src/Hemou.Infrastructure/Evaluation/`, `eval/` | Golden dataset (`eval/golden-dataset.json`: ≥50 curated questions spanning US-1–US-5, revisions, abstention, and ACL cases, referencing synthetic corpus IDs); Domain: `EvalRun` aggregate root (`EvalResult` entities, `EvalMetrics`: Recall@k, MRR, citation precision, groundedness, abstention accuracy, metadata accuracy; `EvalRegressionDetected` domain event), `IEvalRunRepository`; Application: `RunEvaluationCommand`, `ListEvalRunsQuery`, `CompareEvalRunsQuery`; Infrastructure: `EfEvalRunRepository`, `EvaluationRunner` (reuses M2 `MetadataAccuracyBenchmark` + retrieval/citation/abstention/groundedness evaluators) + CLI entry point | `Hemou:Evaluation:{DatasetPath, RetrievalTopK, MinRecallAtK, MinMrr, MinCitationPrecision, MinAbstentionAccuracy, MinMetadataAccuracy}` | Unit tests for metric calculations (`Recall@k`, `MRR`, regression detection); integration smoke test running subset against Testcontainers Postgres | **Flag (>5 files / >200 lines):** `Evaluation` domain/application/infra + ≥50-question golden dataset |
| **C6** | Angular Audit Viewer, Eval Dashboard & Chat Feedback buttons (`FR-AUD-2`, `FR-EVAL-3`, `FR-CHAT-5`) | `web/src/app/features/audit/`, `web/src/app/features/evaluation/`, `web/src/app/features/chat/` | `FeedbackButtonsComponent` (thumbs up/down + reason tag popover on assistant messages), `AuditViewerComponent` (filters by user, date, tool, action; chain-integrity status badge; CSV/JSON export), `EvalDashboardComponent` (run history table, metric trend comparison across model/prompt/index versions, regression highlights) | — | Angular unit tests + Playwright e2e smoke test (submit feedback, view & export audit log as `Auditor`, inspect eval run comparison) | **Flag (>5 files / >200 lines):** 3 Angular feature views |
| **C7** | CI evaluation smoke test (`PG-4`, `QA-4`), ADR & docs | `.github/workflows/ci.yml`, `docs/`, `README.md` | Extend GitHub Actions CI with deterministic retrieval + metadata accuracy evaluation smoke test failing PRs on threshold regression; ADR `0010-transactional-outbox-and-hash-chained-audit.md`; updated `docs/configuration.md`, `docs/security.md`, `README.md` | — | CI green with eval smoke job + `Hemou.Architecture.Tests` | Within budget (docs + CI) |

---

## 4. Domain design

| Aspect | M6 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `Audit` (new full context), `Evaluation` (new full context), `Conversation` (feedback on `Message`), Cross-cutting Infrastructure (`Outbox`, `Observability`) |
| **Aggregates & invariants** | **`AuditEntry`** (`Audit`): immutable once created; sequential `ChainHash` derived from `prev_hash` + canonical payload; cannot be mutated or deleted.<br/>**`EvalRun`** (`Evaluation`): owns `EvalResult` items and `EvalMetrics`; once finalized (`Completed`), metrics are immutable; raises `EvalRegressionDetected` when any metric drops below configured threshold or baseline.<br/>**`Conversation`** (`Conversation`): `Message` accepts user `Feedback` only on assistant messages belonging to that conversation. |
| **Value objects** | `AuditEntryId`, `ChainHash`, `RedactionPolicy`, `EvalRunId`, `EvalMetrics`, `EvalBaseline`, `Feedback` (`Rating`, `ReasonTag`). |
| **Domain & integration events** | Domain events: `AuditEntryAppended`, `EvalRunCompleted`, `EvalRegressionDetected`. Integration events consumed by `Audit` via transactional outbox: `AnswerGenerated`, `ApprovalDecisionAudited`, `WriteToolExecuted`, `AccessDenied`, `DocumentIngested`, `CorrectionApplied`. |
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
| **AC-M6-1** | **Given** a chat answer, tool call, or approval decision commits to Postgres, **When** `OutboxDispatcherService` processes the outbox, **Then** an immutable `AuditEntry` is appended with a valid SHA-256 `ChainHash`; attempting an SQL `UPDATE`/`DELETE` fails at the DB layer, and tampering with any stored payload causes `VerifyAuditChainQuery` to report chain failure. | `FR-AUD-1` | Integration (Testcontainers) |
| **AC-M6-2** | **Given** an `Auditor` user viewing the Audit Viewer, **When** filtering by user, date range, tool, or action type and exporting CSV/JSON, **Then** matching entries are returned, non-`Auditor` users receive HTTP `403`, and exported files reflect active redaction policies. | `FR-AUD-2` | API, Angular unit, e2e (Playwright) |
| **AC-M6-3** | **Given** configured PII patterns, M2 personal-data tagged fields (`drawn_by`, inspector names), and retention window, **When** audit entries are written, exported, or aged past `RedactPromptsAfterDays`, **Then** PII is masked consistently and expired prompt payloads are redacted without breaking hash-chain verification. | `FR-AUD-3`, `NFR-PRIV-1` | Unit, integration (Testcontainers) |
| **AC-M6-4** | **Given** an assistant answer in chat, **When** the user clicks thumbs up or down with an optional reason tag, **Then** the `Feedback` value object is persisted on that message and linked for evaluation review. | `FR-CHAT-5` | API, Angular unit |
| **AC-M6-5** | **Given** the ≥50-question golden dataset in `eval/golden-dataset.json`, **When** `EvaluationRunner` executes locally or in CI (smoke subset), **Then** it computes Recall@k, MRR, citation precision, groundedness, abstention accuracy, and M2 metadata extraction accuracy, persists an `EvalRun`, and fails the CI check if any metric drops below threshold. | `FR-EVAL-1`, `FR-EVAL-2`, `PG-4`, `QA-4` | Eval, integration, CI |
| **AC-M6-6** | **Given** two or more completed `EvalRun`s with different model, prompt, or index versions, **When** opened in the Angular Evaluation Dashboard, **Then** metric trends and per-metric deltas/regressions are displayed clearly. | `FR-EVAL-3` | API, Angular unit, demo |
| **AC-M6-7** | **Given** an end-to-end chat + retrieval + tool request, **When** inspected in the OTel collector / Aspire Dashboard, **Then** a single correlated trace spans API, Postgres, Ollama, and Mock Internal API with zero secrets or raw JWTs in attributes/logs, and `Hemou.Architecture.Tests` passes. | `NFR-OBS-1`, `NFR-MAINT-1` | Integration, manual, architecture tests |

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

- **LLM-as-judge on 4.8 GB CPU Docker:** Full groundedness scoring over ≥50 questions with a local 3B–4B model can take 10–20 minutes on CPU. Keep the PR CI smoke gate deterministic (retrieval + metadata + fixture citation/abstention), and run full LLM groundedness on demand or nightly.
- **Retention vs hash-chain immutability:** Confirm exact retention strategy (redacting prompt body into a separate `audit_payloads` table whose hash is anchored in immutable `audit_entries` is cleanest so the main chain never needs mutation).

---

## 10. Effort estimate

- **Estimated effort:** 24–32 hours (~3–4 weeks at 6–10 hours/week).
- **Expected file count:** ~32–42 production files (`Audit` context, transactional outbox, PII redactor, OTel setup, `Evaluation` context + runner, 3 Angular views) and ~18–22 test files + `eval/golden-dataset.json`.

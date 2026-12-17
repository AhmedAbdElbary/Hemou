# M6 Prep Digest — Audit, Observability & Evaluation (`v0.7.0`)

**Spec:** `docs/milestones/M006-audit-observability-evaluation.md` | **Domain Model:** `docs/domain-model.md`
**Branch:** `feature/m6-audit-observability-eval` (branched from verified M5 HEAD)
**Primary PRD IDs (9):** `FR-AUD-1`..`FR-AUD-3`, `FR-EVAL-1`..`FR-EVAL-3`, `FR-CHAT-5`, `NFR-PRIV-1`, `NFR-OBS-1`
**Extensions:** `PG-4`/`QA-4` (deterministic CI eval smoke gate), `FR-DI-2` (redaction of M2 PII-tagged fields)
**Audit Depth:** Light (escalate to Deep on any red finding)

---

## 1. Recommended 3-Phase Split (≤4 Opus Turns)

| Phase | Spec Commits | Scope & Core Deliverables | Key Gate Checks |
| :---: | :---: | :--- | :--- |
| **Phase A** | **C1, C2, C3** | DbUp migrations: `outbox_messages`, `outbox_consumer_dedupe` (unique `(consumer_name, event_id)`), `audit_entries` (BIGSERIAL sequence, `payload_digest`, `prev_hash`, `entry_hash`, `chain_version`, fixed genesis row, append-only DB trigger blocking UPDATE/DELETE), **`audit_payloads`** (separate table for permitted redacted payloads — raw prompts/doc bodies NEVER default payloads; store references), `message_feedback`, `eval_runs`, `eval_results`; `Audit` context (`AuditEntry`, `AuditChainVerifier` reporting `"chain valid; payload expired/unavailable"` for expired payloads + verifying surviving payloads match digest, `IAuditEntryRepository`, versioned V1 integration contracts mapped for EVERY `FR-AUD-1` action — never raw domain events across contexts); `OutboxUnitOfWorkDecorator` + `OutboxDispatcherService` (recoverable claims, atomic dedupe, transaction-scoped lock across head read → seq → hash → insert → commit); `RegexAndFieldPiiRedactor` (M2 PII tags on answers/logs/exports) + `AuditRetentionWorker`; `Feedback` VO + Admin-only `/api/audit*` endpoints (`Admin` allowed; non-Admin 403; `Auditor` dropped from v1 role catalog) | `dotnet build -warnaserror`, `Hemou.Architecture.Tests`, Testcontainers concurrent-writer chain + crash-both-sides-of-ack outbox + metadata/payload tamper + retention-expiry verifier tests, sentinel privacy tests, Admin-only 403 tests |
| **Phase B** | **C4, C5** | OpenTelemetry SDK + pinned GenAI semconv (operation, provider, model, input/output tokens, duration, streaming timing; **content/prompt capture strictly OFF**; optional `observability` Compose profile with OTel Collector + Aspire Dashboard — permissive only); versioned ≥50-question `eval/golden-dataset.json` + `Evaluation` context (`EvalRun`, `EvalMetrics` covering ALL PRD §1.5 targets: faithfulness ≥0.85, citation precision ≥0.90, recall@10 ≥0.85, M2 field accuracy ≥95%, unauthorized 0, CPU p95 TTFT <8s, re-ingest unchanged 0, latency, token cost + separate MRR/abstention; unmeasured metrics reported as `"unmeasured"`, NEVER `"passed"`; deterministic PR smoke mode on frozen corpus/embeddings vs local/nightly sequential `llama3.2:3b` judge marked **diagnostic**) | Full `dotnet test`, OTel GenAI telemetry + sentinel zero-leak tests, eval metric unit tests + deterministic Testcontainers smoke run |
| **Phase C** | **C6, C7 + assumptions** | Angular `FeedbackButtonsComponent`, `AuditViewerComponent` (Admin-gated, chain badge, CSV/JSON export), `EvalDashboardComponent` (measured vs `"unmeasured"` + diagnostic judge markers); CI deterministic eval smoke gate (`.github/workflows/ci.yml`), ADR `0010`, docs, `docs/assumptions-and-decisions.md` | `ng lint/test/build`, Playwright e2e smoke test |

---

## 2. Critical Pitfalls & Non-Negotiables (Opus Risk Checklist)

1. **Payload separation reconciles retention with immutability:** NEVER update/delete `audit_entries`; expire rows in `audit_payloads` and append a `RetentionPayloadPurged` event.
2. **Crash-safe outbox:** Unique `(consumer_name, event_id)` dedupe committed in the same transaction as consumer side effects; test crash BEFORE and AFTER consumer commit.
3. **Zero content in telemetry/audit defaults:** Sentinel tests across logs, traces, exceptions, and responses; `CaptureGenAiContent = false` by default.
4. **Honest eval reporting:** PR CI smoke runs deterministic retrieval/citation/abstention/M2-field checks only; unmeasured LLM metrics are `"unmeasured"`, NEVER `"passed"`.

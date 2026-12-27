# Hemou next phases: measure first, then extend the application

**Status: proposed, not shipped.** This roadmap follows the [delivery plan](delivery-plan.md). It describes work to review and measure, not deployment results, approved dependencies or a replacement for the [ADRs](../adr/README.md).

Hemou is a self-hostable enterprise AI application, not a second evaluation platform. Use one public drawing change to demonstrate three outcomes: retries leave one correct revision indexed, an answer points to the right region, and an operator can detect and recover stalled work. Measure the change independently through EvalGate **before** enabling visual retrieval.

**Execution guide:** [Phase I](#phase-i-evalgate-integration-first) · [Phase A](#phase-a-distributed-delivery-and-caching) · [Phase B](#phase-b-multimodal-engineering-evidence) · [Phase C](#phase-c-optional-azure-and-service-objectives) · [Developer orchestration](#developer-orchestration) · [Schedule](#four-developer-schedule) · [Owner decisions](#open-decisions)

## Who needs what

| User | Scenario | Observable outcome |
|---|---|---|
| Document controller | Two workers see a revision during a broker interruption. | One current document and one committed projection for the revision, with retriable work and an audit trail. |
| Engineer | A synthetic drawing changes valve V-7 from 40 to 50 mm. | The default answer cites Rev B. An authorized historical lookup cites Rev A. Selecting either citation opens the correct region. |
| Reviewer | A generated caption contradicts a legible table. | The original is available for inspection. Uncertain values go to review and cannot replace a correction. |
| Maintainer | A PR changes parsing or retrieval. | Compare the same questions and inspect quality, p95 latency and token deltas, including failed cases. |
| Operator | Ingestion appears healthy while work ages. | See oldest pending age, dead letters and a linked recovery procedure. |

## Scope and boundaries

| Phase | Deliver | Do not introduce |
|---|---|---|
| I: measure | Opt-in EvalTarget v1, a trusted PR check and a frozen pre-vision benchmark. | Embedded EvalGate, replacement of native evaluation or removal of the deterministic CI gate. |
| A: deliver | Optional broker notifications, distributed caching and safe replay. PostgreSQL owns jobs. | A second job state machine, saga, semantic answer cache or mandatory broker. |
| B: explain | PDF drawings, tables, still images, local vision, joint retrieval and Angular highlights. | Voice, audio, CAD authoring, arbitrary cloud AI uploads, a UI rewrite or autonomous engineering decisions. |
| C: operate | Optional Azure Container Apps, Service Bus, an isolated Function, managed PostgreSQL, identity, Terraform and service objectives. | Mandatory cloud, AKS, a Cosmos DB copy, Kafka, event sourcing, another IaC implementation or a GitOps rollout. |

Keep the [local quickstart](../../README.md) and its prerequisites. No Azure credentials, Redis, broker or vision model may be required by the default path:

```sh
docker compose -f docker-compose.yml -f docker-compose.local.yml up -d --build
```

Use opt-in profiles or overlays for approved services. EvalGate owns its application stack, scoring, pricing and PR gate decisions. Hemou supplies authorized evidence, retains its native checks and decides whether a feature is safe to enable. Only the two EvalTarget operations below cross the application boundary. Do not use private documents, employment data or credentials in fixtures.

## Starting point

Source and configuration reviewed at [f9e9763](https://github.com/AhmedAbdElbary/Hemou/tree/f9e976329f72d4a0446a3e72923e9b7aaae5df89), the `develop` base of this review. Recheck the target revision, contribution rules, ADRs, latest migration, CI filters and dependency terms before implementation. Paths in code spans are repository-relative unless abbreviated below.

| Existing surface | Consequence |
|---|---|
| [Contributing rules](../../CONTRIBUTING.md), [architecture](../architecture.md), [architecture tests](../../tests/Hemou.Architecture.Tests) | .NET 10, nullable, warnings as errors and bounded contexts. Extend vertical slices; calls between contexts go through public Application contracts. |
| ADRs 0001-0006, [migrations](../../src/Hemou.Infrastructure/Persistence/Migrations) through `0025` | EF Core writes, Dapper reads/projections, embedded DbUp SQL and PostgreSQL/pgvector. Knowledge and Retrieval projections share one Npgsql transaction. No EF migrations or cross-context SQL shortcuts. |
| [Ingestion worker](../../src/Hemou.Infrastructure/Knowledge/Ingestion/IngestionWorker.cs), ADR 0005, [migration 0007](../../src/Hemou.Infrastructure/Persistence/Migrations/0007_upload_jobs_and_creator.sql) | FullSync, Reprocess and SingleDocument use database claims, lease renewal and stale-heartbeat recovery. The active-source unique index **excludes SingleDocument**. It cannot deduplicate individual uploads or broker deliveries. |
| [Unit of work behavior](../../src/Hemou.Application/Common/Behaviors/UnitOfWorkBehavior.cs), [outbox decorator](../../src/Hemou.Infrastructure/Outbox/OutboxUnitOfWorkDecorator.cs), ADR 0010 | `StartIngestionJobHandler` and `ReprocessDocumentsHandler` signal after saving but **before** the pipeline commits. `UploadDocumentCommand` is not marked transactional. Buffered events flush at `CommitAsync`, not `SaveChangesAsync`. |
| [Outbox](../../src/Hemou.Infrastructure/Outbox), [caches](../../src/Hemou.Infrastructure/Caching), [backplane](../../src/Hemou.Infrastructure/Backplane) | Leased dispatch, retries, dead letters, deduplication, hash-chained audit, ACL-aware retrieval caching, bounded embedding caching and a PostgreSQL epoch already exist. Extend them without weakening revocation or audit. |
| ADR 0006, `PdfPigDocumentParser`, `ImageOcrParser`, `PdfOcrFallback`, `DocumentChunkIndexingService`, [preview drawer](../../web/src/app/features/preview/source-preview-drawer/source-preview-drawer.component.ts) | Text/OCR, revision groups, corrections, review, page/box locators and revision citations exist. The drawer supplies unit page dimensions. Verify transforms before storing new geometry; reuse the viewer. |
| [Chat handler](../../src/Hemou.Application/Conversation/StreamChatReplyHandler.cs), [stream result](../../src/Hemou.Application/Conversation/StreamChatReplyResult.cs), ADRs 0007-0009 and 0012-0016 | Structured metadata queries can bypass hybrid retrieval. The stream exposes first token, updates, model and citations, not explicit usage totals or final packed contexts. Preserve code/API citations, graph behavior, approvals, ACLs and egress rules. |
| [Evaluation endpoints](../../src/Hemou.Api/Endpoints/EvaluationEndpoints.cs), [golden dataset](../../eval/golden-dataset.json), [Caddy](../../docker/caddy/Caddyfile) | Admin `/api/eval/runs` and existing fixtures are not EvalTarget. Caddy handles `/api/*` then falls back to the frontend. The external v1 draft is not tracked here; its exact behavior remains unverified. |
| [Compose](../../docker-compose.yml), [collector](../../infra/otel), [alert rules](../../docker/observability/rules/hemou-alerts.yml), [CI](../../.github/workflows/ci.yml) | Optional OCR, S3 and observability exist. Extend telemetry and checks on `develop` and `master`; distinguish mocked browser proof from real ingress and live-stack evidence. |

## Proposed architecture

```mermaid
flowchart LR
  E[EvalGate Action] -->|EvalTarget v1| H[Caddy and API]
  U[Angular] --> H
  H --> Q[Conversation and Retrieval]
  H --> K[Knowledge jobs]
  K -->|atomic job and enabled event| D[(PostgreSQL and outbox)]
  K -->|post-commit wake| W[Leased ingestion worker]
  W -->|poll and claim| D
  D --> M[Optional MassTransit relay]
  M --> R[RabbitMQ or Service Bus]
  R -->|durable receipt then wake| W
  W --> P[Isolated ParseWorker]
  W --> V[Optional local vision]
  W -->|atomic projection| D
  Q --> D
  Q --> C[(Optional distributed cache)]
  F[Isolated Function] -->|scoped intake| H
  H --> O[OTel and metrics]
  W --> O
```

Arrows show runtime interactions, not project references. `IndexRequestedV1`, `RegionV1` and the intake envelope are private Hemou proposals, not additions to EvalTarget.

### I. Establish the contract and the control run

**Contract authority.** Obtain `contracts/EvalTarget_v1.openapi.yaml` (`1.0.0-draft`, OpenAPI 3.1) from the shared contract owner and pin its digest as the test oracle. The following is the intended mapping, subject to [Q1 and Q2](#open-decisions). Reconcile discrepancies with both owners; do not edit the shared draft unilaterally.

| Operation | Proposed behavior when enabled |
|---|---|
| `GET /eval/v1/health` | Unauthenticated per the draft operation. Return `status: ok`, `target_name`, deployed SHA as `target_version` and `default_model`, without connection details. |
| `POST /eval/v1/query` | Require a scoped bearer under existing JWT validation, not an admin credential. Accept a required string `question`, optional `conversation_id`, integer `top_k` from 1 through 50 and free-form `metadata`. |

Default the adapter off. Route only the specified paths through Caddy before SPA fallback. Test disabled behavior, wrong methods and non-HTML API responses through the proxy. Keep admin routes and streamed chat JSON unchanged.

1. Bind external conversation strings to authenticated owners in isolated evaluation history. Never treat them as trusted internal GUIDs. Accept allowed correlation keys and authorized document/revision filters. Unknown metadata grants no access; never accept principals, tool grants or target URLs from it. Omit absent optionals and settle explicit nulls against the draft.
2. Use an Application Evaluation handler through a public Conversation contract, reusing authorized packing and generation. Do not invoke another context's private handler. Disable write tools, isolate persistence from normal chat, and keep read access subject to the caller's current ACLs.
3. Pass `top_k` to `HybridSearchQuery`. Define and test the corresponding evidence limit for structured metadata before packing; never truncate only the response. On **both** routes enforce exact authorized document/revision selectors needed by the frozen suite in Phase I. `IncludeSuperseded` alone broadens retrieval. Never silently ignore a selector, substitute a sibling or reuse another filter's cached result. Phase B extends this behavior to visual evidence.
4. Capture only the final ACL-verified passages and structured evidence actually sent after guardrails and trimming. Do not reconstruct from snippets or run retrieval again. Preserve the first token once, drain and dispose the stream, honor cancellation and capture provider usage without double counting cumulative updates. Distinguish evidence included in the prompt from references actually cited in the answer.

| Response | Evidence rule |
|---|---|
| `answer`, `contexts` | Each context has string `id`, `text`, `source`; optional `page`, `bbox: [x0,y0,x1,y1]`, `score`. Optional `citations` references only cited context IDs. |
| `usage.prompt_tokens`, `usage.completion_tokens`, `usage.model`, integer `latency_ms`, W3C `trace_id` | Actual usage across applicable calls. Verified no-call abstention can report zero. Unknown usage after a call is not zero. |
| Errors | Exercise invalid requests (400), missing/invalid bearer (401), insufficient scope per the agreed contract, throttling (429) and target failures including absent required telemetry (500). No internal error details. |

**Bootstrap, then enforce.** `EG-P3-S03` (Action) and `EG-P3-S04` (release) are external prerequisites for live checks. `EG-P4-S01` consumes the result; it does not block adapter development.

1. Capture a trusted pre-B reference without claiming a passing comparison. Review and approve its ID before enforcing a baseline-dependent check.
2. Show a controlled failing revision and a repaired revision against the same approved reference. Verify the health SHA against each candidate and archive the real proxy responses, trace links and reports for the public suite.
3. Approve and freeze the repaired pre-B run for Phase B. Never overwrite it. A mock or unpaired run cannot close Phase I.

Pin the released Action by commit SHA. Use a protected workflow, trusted isolated runner and scoped credentials. Never run untrusted fork code with privileged secrets; retain offline checks and require a trusted rerun for live evidence. After bootstrap, a breach, timeout, missing baseline or inconclusive mandatory metric cannot pass. EvalTarget reports spend after calls: use monitored mode and local model limits, not a claimed hard pre-call cap.

### A. Improve delivery without moving job ownership

**Producer.** Cover full sync, reprocessing (including per-document work) and uploads. In broker mode buffer `IndexRequestedV1 {eventId, jobId, kind, correlationId, occurredAt}` before commit in the **same transaction** as the new job. Include no file, prompt or secret. Ensure uploads participate in that transaction without holding it over blob transfer. Move the local signal to actual post-commit success for all producers. Rollback and job conflicts must not publish or wake for nonexistent work. With transport disabled, retain local wake and polling without accumulating undeliverable relay events.

**Relay and receipt.** A dedicated existing-outbox consumer handles only the new event type and awaits broker confirmation before acknowledging delivery. Do not add a second producer outbox or alter audit serialization. Commit a durable consumer/event receipt before acknowledging the notification; wake the worker after receipt commit. Redelivery cannot create a job. Polling recovers a lost wake. PostgreSQL lease tokens and guarded writes fence stale workers. Promise one committed effect, not exactly-once execution.

**Recovery.** Apply bounded backoff with jitter to transport and consumer failures, not parsing errors. Quarantine poison envelopes. Distinguish MassTransit error queues, native broker DLQs and application outbox dead letters. Support operator replay by original event ID with audited outcomes, including an already accepted event. Test crashes before and after confirmation and receipt, worker loss, backlog drain with the broker down, and audit-chain validity.

**Cache and coordination.** Behind existing ports, key exact retrieval by deployment, index/profile/version, authoritative database epoch, normalized query and all filters (including exact revision), top-k, caller principal digest and model revision. Embeddings also require content hash and dimensions. Bound size and TTL; keep raw queries out of keys. Verify ACLs on hits, bypass on unknown epoch and invalidate on ACL, revision, deletion and data subject request (DSR) changes. A process-local counter is not a cross-node epoch.

Use owner-token advisory leases per indexing key with conditional renewal and release. Stop an active attempt on lease loss; PostgreSQL still fences final writes. If Redis is unavailable, new work uses database coordination and uncached reads. No semantic reuse across authorization boundaries. All named transport and cache dependencies remain subject to Q3.

### B. Retrieve and display revision-specific regions

| Candidate | Decision criteria |
|---|---|
| Existing PdfPig/OCR, isolated .NET page rasterizer and local vision | Preferred. Benchmark scanned, rotated and vector drawings. Approve native assets, renderer and weights first. |
| Docling sidecar | Consider only if native table extraction fails the agreed fixture gate. Compare cell accuracy, memory, startup, licensing and a bounded local interface before approval. |
| PyMuPDF | Do not adopt without resolving licensing against repository policy. No extra parser service just to demonstrate another runtime. |

**Geometry.** `RegionV1` carries document/content hash, revision identity, one-based page, kind (cell, callout or image), bounds, original dimensions, rotation, extracted text, caption provenance and confidence. Normalize to upright bottom-left unit coordinates after crop and rotation. Retain the source transform; convert once at each boundary to the confirmed v1 or viewer convention. A standalone image is page 1. Validate finite, ordered, in-bounds boxes. Omit an unknown box rather than highlighting a full page. Originals use `IBlobStore`; derivations inherit ACL, retention and erasure rules.

**Extraction.** Prefer text, then OCR for scans. Keep parsing and rendering isolated, bounded and network-free. Invoke optional local Ollama vision from the authorized orchestration layer, not the parser. Separate generated captions from grounded text. Validate title-block values; disagreement goes to `NeedsReview` and cannot overwrite human corrections. If inference fails, report text-only degradation without fabricated visual evidence. Text redaction is not image redaction; raw drawings and crops stay local.

**Projection and retrieval.** Use a pinned joint encoder for both image crops and text queries. Separate model/dimension-specific pgvector projections from existing text vectors. Fuse authorized ranked lists using reciprocal rank, not raw distances across incompatible spaces. Parse and embed before sorted revision locks, reload fresh state, preserve corrections and update Knowledge and Retrieval atomically under ADR 0006. Project `revision_groups.current_document_id` consistently to current-revision flags. Explicit history selects only the authorized requested revision. Recompute current on deletion and evict derived artifacts.

**Angular.** Extend citation chips, the preview drawer and local PDF worker. Show revision, page, crop and provenance with keyboard navigation, zoom and a plain-page fallback. Verify the selected sibling and region at different zoom levels; denial must not reveal content. Preserve code and API chips.

**Independence.** Use existing FullSync, Reprocess and SingleDocument jobs. Prove B without A first; repeat with A when available. A deployment, live broker or cloud environment is not a prerequisite for the quality comparison.

### C. Operate an optional Azure profile

Use **Azure Container Apps** rather than AKS for managed revisions, internal ingress and bounded replicas. Run the same images with a polling worker that cannot scale to zero. Run one migration job before rollout and prevent competing startup migrations. Require private database connectivity and shared durable blobs. Verify Azure Files mount semantics with the existing filesystem provider before scaling; no replica-local corpus. Require compatible private inference and enforce local-only image handling. Stop the demo if these constraints cannot be met; never fall back to public AI.

| Area | Proposed design |
|---|---|
| `deploy/terraform` | Bootstrap locked Azure Storage state with separate environment keys. Define network/private DNS, identities, Key Vault, PostgreSQL Flexible Server with allowlisted `vector`, Service Bus, Container Apps, registry, isolated .NET Function and storage, Application Insights and diagnostics. |
| Access and deployment | Separate GitHub OIDC plan/apply roles. Protect apply and bind approval to the reviewed plan digest. Restrict state; never output secret values. Use managed identity for supported Key Vault references, Entra tokens for service callers and existing policies for users. |
| Intake | Function consumes a **separate** Service Bus queue for approved sources. Validate allowlisted source and request ID. Submit through a scoped, authenticated Application command. Persist the request-to-job mapping atomically with the job. Retry timeouts with the same key; reject conflicting reuse. |
| Ownership | The Function neither consumes the worker queue nor writes Knowledge tables. Keep PostgreSQL authoritative for jobs, audit, revisions and conversations. No Cosmos DB replica without a demonstrated partitioning need. Bicep is a comparison note only. |

Extend OpenTelemetry to Application Insights and the existing Prometheus/Alertmanager stack. Keep queue delay separate from processing time. Use bounded labels such as profile, outcome and transport; trace IDs belong in exemplars. Grafana is operator-provided only under [ADR 0015](../adr/0015-production-readiness-and-compliance.md), never a bundled image.

**Proposed objectives, not observations.** Revisit after representative load. Link alerts and dashboards to runbooks. Test firing, recovery, zero traffic and absent telemetry separately.

| Signal and objective | Alert and first response |
|---|---|
| Retrieval p95 <= 2 s excluding generation | Five-minute histogram quantile above target for 10 min with >=20 samples. Inspect the index plan and model latency. |
| Retrieval errors <1% over 30 days | Errors / attempts >2% for 10 min with >=100 attempts. Valid empty results are not errors. Inspect dependency spans. |
| Unresolved DLQ/error depth = 0 | Any queue nonempty for 5 min. Identify the store and replay one audited ID before bulk recovery. |
| Oldest pending ingestion <300 s | Age above target for 10 min. Check worker heartbeat, lease and backlog before scaling. |

## Technology and engineering rules

Keep existing pins unless a change is necessary. New components are **candidates**, not exceptions to the permissive-only policy. Verify compatible stable releases, transitive dependencies, native assets, images and model terms before approval; lock approved versions or digests. An optional Compose overlay still bundles its images.

| Layer | Existing technology or proposed addition | Constraint |
|---|---|---|
| API and use cases | ASP.NET Core, Mediator, Microsoft.Extensions.AI | .NET 10; reuse secured chat and retrieval. |
| Storage | EF Core, Dapper, DbUp, PostgreSQL/pgvector | Keep atomic projections; verify managed engine parity. |
| Dispatch | MassTransit with RabbitMQ or Azure Service Bus | Q3: approved transport combination only. PostgreSQL remains authoritative. |
| Caching | Redis and .NET client | Q3: no unapproved Redis distribution. Keep the existing local cache and database fallback. |
| Documents | PdfPig, OCR, rasterizer, Ollama VLM, ONNX joint encoder | Q4: review licenses, model digests and resource limits. |
| UI | Angular 21, TypeScript, PDF.js, Vitest, Playwright | Reuse existing lockfile and preview. |
| Operations | OTel, Prometheus, Alertmanager, external Grafana, Application Insights | Retain local observability without cloud or Grafana. |
| Cloud | Terraform, AzureRM, Container Apps, Functions isolated, Key Vault, Entra | Q5: lock providers and verify runtime support before any approved apply. |
| Evaluation | EvalTarget and `evalgate-check` | Q1/Q2: draft digest, released Action SHA and immutable public cases. |

- **Architecture:** one C# type per file, startup-validated typed options, inward Domain/SharedKernel dependencies, Application ports and Result errors, Infrastructure adapters and API composition. Append DbUp scripts only, coordinate numbering after rebase and update the [ERD](../db/erd.md). Expand first; keep old readers working through verification.
- **Safety:** limit parser bytes, pages, pixels, CPU, memory and runtime. Enforce ADR 0016 source classification and egress permission, SSRF controls, PII scrubbing, DSR deletion, immutable audit and human approvals. No content in telemetry, exception details, outbox messages or check summaries.
- **Evidence:** prefer deterministic xUnit and Vitest cases, focused Testcontainers integration, and separately labeled mocked and real-stack Playwright scenarios. Proposed changed executable-line coverage >=80%, excluding generated artifacts. Require stale lease, duplicate delivery, ACL revocation, unknown usage, geometry and migration recovery cases regardless of coverage.
- **Checks:** preserve `dotnet build Hemou.slnx`, the filtered [CI test lane](../../.github/workflows/ci.yml), architecture tests, `EvaluationSmokeIntegrationTests`, web lint/test/build, Docker, secret scanning and ops validation. Run affected LocalStack and performance suites separately. Add deterministic alert-rule tests and protected cloud rehearsals. Never use live cloud credentials on untrusted PRs.
- **Delivery:** confirm the target branch, use Conventional Commits and one reviewable PR per ticket. Require approval for contracts, dependencies, schema, egress or cloud spend. Record positive and negative evidence, reproducible public inputs, config examples, relevant ADR/runbook updates and rollback. Drain messages before disabling transports; preserve durable jobs and compatible schema. Label unmeasured metrics `Unmeasured` and uncalibrated judges `Diagnostic`. A mock or Terraform plan is not a deployment.

## Delivery steps

IDs are stable. `App`, `Infra` and `API` abbreviate `src/Hemou.Application`, `src/Hemou.Infrastructure` and `src/Hemou.Api`. Each owner also owns matching tests and docs. S/M/L are relative scope, not commitments. `[]` means no internal prerequisite or scheduled peer. External decisions are listed separately; a peer is not a prerequisite.

The 19 steps below are split into **37 implementation tickets**. Each diagram uses GitHub issue numbers. Read arrows from blocker to dependent; **all** incoming prerequisites must clear. Dashed arrows are owner approvals or the integration-first review checkpoint, not runtime dependencies. Repeated nodes are handoffs, not extra tickets. Use the [linked schedule](#four-developer-schedule) to open an issue for its full `HM-P…-S…-T…` ID, scope and acceptance criteria.

### Phase I: EvalGate integration first

**Exit:** exact draft fixtures pass through Caddy, a trusted check shows failure and repair, and a pre-B archive exists. Mocks can unblock development, not close the phase.

```mermaid
flowchart TD
  t62["#62 Q2: contract and labels"] -.-> t69["#69 Freeze replay kit"]
  t69 --> t64["#64 Revision filters and limits"]
  t69 --> t67["#67 HTTP routes and Caddy"]
  t64 --> t68["#68 Packed evidence and usage"]
  t68 --> t66["#66 Real ingress integration"]
  t67 --> t66
  t66 --> t65["#65 Fail, repair and freeze baseline"]
  t61["#61 Q1: trusted runner and release"] -.-> t65
```

| ID / title | Inputs to deliverables | Testable acceptance | Owner / conflict | Size / skill | depends_on | parallelizable_with |
|---|---|---|---|---|---|---|
| HM-PI-S01 Freeze fixtures | Shared draft + Q2 public cases to pinned manifest, HTTP examples, mock, error vectors and private evidence stubs | Validate valid/invalid bodies, optionals, IDs, geometry, licenses and hashes. | `eval/target-v1`; contract steward | S / QA contracts | [] | [] |
| HM-PI-S02 Capture evidence | Replay kit to authorized Evaluation handler and packed-context/usage capture | No second search; first token once; both routes respect limits and revision filters; revoked hits absent; unknown usage fails; chat wire unchanged. | App Evaluation/Conversation and required Retrieval contracts; sole chat handler editor | M / .NET AI | [HM-PI-S01] | [HM-PI-S03] |
| HM-PI-S03 Expose routes | Frozen stubs to opt-in endpoints, authorization and proxy rules | Health reports SHA; disabled route unavailable; missing token 401; reject 0/51, accept 1/50; map 429/500; admin routes unchanged. | API Endpoints/startup and `docker/caddy` | S / API | [HM-PI-S01] | [HM-PI-S02] |
| HM-PI-S04 Gate and archive | Real handler + proxy + released Action + Q1/Q2 to protected check and approved pre-B archive | Bootstrap reference, demonstrate failing and repaired SHAs, verify actual contexts, usage and trace links, preserve offline smoke. | `.github/workflows/ci.yml`, `eval/reports`, integration registration | M / CI evaluation | [HM-PI-S02, HM-PI-S03] | [] |

### Phase A: distributed delivery and caching

**Exit:** two replicas survive broker, cache and process failures with one committed projection and a valid audit chain. Default Compose still works.

```mermaid
flowchart TD
  t65["#65 Baseline approved"] -.-> t77["#77 Transport and cache contracts"]
  t77 --> t74["#74 Atomic job and event"]
  t77 --> t73["#73 Revocation-safe cache"]
  t60["#60 Q3: dependency licenses"] -.-> t74
  t60 -.-> t73
  t74 --> t70["#70 Confirmed RabbitMQ relay"]
  t70 --> t76["#76 Receipts and replay"]
  t73 --> t75["#75 Advisory leases"]
  t76 --> t71["#71 Runtime role wiring"]
  t75 --> t71
  t71 --> t72["#72 Two-worker recovery"]
```

| ID / title | Inputs to deliverables | Testable acceptance | Owner / conflict | Size / skill | depends_on | parallelizable_with |
|---|---|---|---|---|---|---|
| HM-PA-S01 Define transport seams | ADRs 0005/0010 to event schema, fake relay, cache/lease interfaces and delivery matrix; Q3 gates adoption | All job kinds round-trip without sensitive content; disabled transport retains local wake. | App Knowledge contracts and transport ADR | S / .NET architecture | [] | [HM-PB-S01, HM-PC-S01, HM-PC-S02] |
| HM-PA-S02 Relay to RabbitMQ | Event fixtures to transactional producers, relay, receipts, retry, quarantine, replay and approved overlay | Rollback sends nothing on each producer; wake follows commit; crash after publish does not duplicate work; poison replay audited. | Infra Outbox/Knowledge, App job creation paths, own DbUp script; preserve audit consumers | L / messaging | [HM-PA-S01] | [HM-PA-S03, HM-PB-S02, HM-PB-S03, HM-PC-S03] |
| HM-PA-S03 Add Redis tier | Cache fixtures to optional exact retrieval/embedding caches, conditional leases and fallback | Cross-node revocation invalidates hits; expired owner cannot release successor; outage recomputes without stale results. | Infra Caching/Backplane and approved overlay; no shared worker edits | M / Redis | [HM-PA-S01] | [HM-PA-S02, HM-PB-S02, HM-PB-S03, HM-PC-S03] |
| HM-PA-S04 Exercise recovery | Relay + cache to registration, two-worker matrix, drain and rollback report | Kill lease holder, reclaim, verify projection and audit chain; polling drains backlog offline; feature-off smoke passes. | Infra ingestion composition, `scripts/ops`; no cloud bindings | M / reliability | [HM-PA-S02, HM-PA-S03] | [HM-PB-S04, HM-PC-S04, HM-PC-S05] |

### Phase B: multimodal engineering evidence

**Exit:** authorized region drilldown works and the paired report meets the frozen gate, or the feature stays off.

```mermaid
flowchart TD
  t65["#65 Approved baseline"] -.-> t83["#83 RegionV1 and fixtures"]
  t59["#59 Q4: local models and limits"] -.-> t83
  t83 --> t82["#82 Bounded page rendering"]
  t82 --> t78["#78 OCR, cells and callouts"]
  t78 --> t80["#80 Local captions and vectors"]
  t80 --> t81["#81 Region storage"]
  t81 --> t79["#79 Atomic projections"]
  t79 --> t87["#87 Fusion and citations"]
  t83 --> t84["#84 Angular revision preview"]
  t84 --> t85["#85 Zoom and overlays"]
  t85 --> t86["#86 Live clicks and paired runs"]
  t87 --> t86
  t65 --> t86
  t86 --> t88["#88 Metrics and release decision"]
```

| ID / title | Inputs to deliverables | Testable acceptance | Owner / conflict | Size / skill | depends_on | parallelizable_with |
|---|---|---|---|---|---|---|
| HM-PB-S01 Specify visual evidence | ADR 0006 + Q2/Q4 to parser decision, RegionV1 fixtures and preview examples | Cover text, scan, rotation, image, table and siblings; record cell accuracy, memory, latency and transform round-trip. Evaluate fallback only on gate failure. | `samples` visual subset, App Knowledge parsing contracts; frozen manifest read-only | S / document AI | [] | [HM-PA-S01, HM-PC-S01, HM-PC-S02] |
| HM-PB-S02 Extract regions | Region fixtures to bounded rendering, OCR alignment, cell/callout detection, captions and joint encoding | Known cell and rotated box match; reject oversized pages; review uncertainty; no external transmission. | ParseWorker, Infra Knowledge parsing and AI adapters; no SQL | L / .NET vision | [HM-PB-S01] | [HM-PA-S02, HM-PA-S03, HM-PB-S03, HM-PC-S03] |
| HM-PB-S03 Extend Angular preview | Frozen mock DTOs to overlays, zoom, provenance, revision badge and accessible fallback | Playwright opens correct sibling and region at two zooms; missing box shows page; denial hides content; code/API chips unchanged. | `web/src/app/features/preview`, chat chips and translations | M / Angular | [HM-PB-S01] | [HM-PA-S02, HM-PA-S03, HM-PB-S02, HM-PC-S03] |
| HM-PB-S04 Project and retrieve | Parser + region contract to atomic visual projections, ACL-filtered fusion, historical selection and citation mapping | Concurrent revisions leave one current; exact historical A; deletion promotes survivor; correction survives; reject stale ACL and wrong dimensions. | App Knowledge indexing, Retrieval contracts, Infra projections, own DbUp script; no dispatch edits | L / pgvector | [HM-PB-S02] | [HM-PA-S04, HM-PC-S04, HM-PC-S05] |
| HM-PB-S05 Compare before/after | Approved baseline + UI + projection to real browser evidence, paired export and release decision | Same cases, judge, hardware and price basis; include misses, failures and live revision/region clicks; apply the frozen gate. | `eval/reports/visual`, browser integration and docs; never overwrite baseline | M / QA evaluation | [HM-PI-S04, HM-PB-S03, HM-PB-S04] | [HM-PC-S06] |

### Phase C: optional Azure and service objectives

**Exit:** protected apply, traceable ingestion, alert/recovery exercise, teardown and independent local startup. Without Q5 approval, report validation only; the live exit stays open.

```mermaid
flowchart TD
  t65["#65 Baseline approved"] -.-> t96["#96 Environment contracts"]
  t65 -.-> t92["#92 Metrics interface"]
  t96 --> t93["#93 State, network and identity"]
  t93 --> t90["#90 Platform modules"]
  t90 --> t91["#91 Protected apply and parity"]
  t63["#63 Q5: cloud approval"] -.-> t91
  t91 --> t94["#94 Service Bus binding"]
  t76["#76 A: durable receipts"] --> t94
  t94 --> t89["#89 DLQ signals and replay"]
  t92 --> t89
  t92 --> t95["#95 Alerts and runbooks"]
  t91 --> t100["#100 Idempotent intake"]
  t100 --> t97["#97 Function and app rollout"]
  t72["#72 A: recovery proof"] --> t98["#98 Cloud recovery drill"]
  t89 --> t98
  t95 --> t98
  t97 --> t98
  t98 --> t99["#99 Rollback and teardown"]
```

The Service Bus recovery ticket needs the **metrics interface** from #92, not the finished dashboard from #95. This is a ticket-level handoff: build the binding and dashboard independently, then require both for the drill. Never wait for a ticket to close before performing mandatory safety cleanup.

| ID / title | Inputs to deliverables | Testable acceptance | Owner / conflict | Size / skill | depends_on | parallelizable_with |
|---|---|---|---|---|---|---|
| HM-PC-S01 Freeze environment interfaces | Deployment constraints to module contracts, mock outputs, identity matrix, intake envelope and OIDC workflow skeleton | No plaintext secrets; untrusted PR cannot apply; document Q5 cost, teardown and state prerequisites. | `deploy/terraform` root and dedicated workflow; no CI edits | S / Terraform | [] | [HM-PA-S01, HM-PB-S01, HM-PC-S02] |
| HM-PC-S02 Extend observability | Collector + objectives to instruments, transport-neutral status, rules, dashboard and runbooks | Synthetic series fire and clear four alerts; distinguish absent metrics, zero traffic and empty hits; dashboard imports. | Infra Observability, `docker/observability`, `infra/otel` | M / SRE | [] | [HM-PA-S01, HM-PB-S01, HM-PC-S01] |
| HM-PC-S03 Provision platform | Environment contract to modules, locked backend, reviewed plan and approved environment outputs | Format and validate; protected apply only after Q5; second plan empty; verify private DB, vector and denied secret read. | `deploy/terraform/modules` and environment composition; sole state writer | L / Azure IaC | [HM-PC-S01] | [HM-PA-S02, HM-PA-S03, HM-PB-S02, HM-PB-S03] |
| HM-PC-S04 Bind Service Bus | Relay + Azure outputs to identity-based transport, separate intake queue and broker metrics | Reuse event fixtures; lost acknowledgement redelivers safely; distinguish DLQ/error queue; RabbitMQ unchanged. | Infra transport adapter and binding overlay; no worker core edits | M / Azure messaging | [HM-PA-S02, HM-PC-S03] | [HM-PA-S04, HM-PB-S04, HM-PC-S05] |
| HM-PC-S05 Deploy intake and runtime | Outputs + intake schema to isolated Function, scoped endpoint, idempotency mapping, API/worker/web and migration job | Retry returns same job; invalid source rejected; restart retains blobs; managed identity works; no secret in traces. | Function project, solution, intake endpoint, own DbUp script; steward merges startup | M / .NET Azure | [HM-PC-S03] | [HM-PA-S04, HM-PB-S04, HM-PC-S04] |
| HM-PC-S06 Rehearse operations | Local recovery + signals + cloud transport/runtime to intake, outage, rollback and destroy evidence | Trace Function to completed job; alert fires and clears; restore prior revision; verify cleanup and default Compose. | Deployment workflow, `docs/runbooks` cloud guide and evidence; sole apply operator | M / SRE | [HM-PA-S04, HM-PC-S02, HM-PC-S04, HM-PC-S05] | [HM-PB-S05] |

## Dependencies and parallel execution

Treat the seven waves as review groups, **not synchronized start barriers**. After the approved Phase I baseline, pull each ticket as soon as its own GitHub blockers clear and the required editor is free. For example, rendering can start once RegionV1 is frozen, even if the dashboard is unfinished. The table omits `HM-`.

```mermaid
flowchart LR
  I["I: measure (6 tickets)"] -.-> A["A: delivery (8 tickets)"]
  I -.-> B["B: visual evidence (11 tickets)"]
  I -.-> C["C: platform and operations (12 tickets)"]
  A -->|receipts and recovery proof| C
  B --> Quality["Local quality decision"]
  C --> Ops["Cloud rehearsal and teardown"]
```

| Wave | Scheduled peers | Merge checkpoint |
|---|---|---|
| 1 | PI-S01 | Shared draft fixtures, private stubs and public cases frozen. |
| 2 | PI-S02, PI-S03 | Bind the real handler in place of the mock. |
| 3 | PI-S04 | Trusted fail/fix comparison and approved pre-B archive before visual rollout. |
| 4 | PA-S01, PB-S01, PC-S01, PC-S02 | Independent transport ports, region examples, environment interfaces and signal fixtures. |
| 5 | PA-S02, PA-S03, PB-S02, PB-S03, PC-S03 | Local adapters, parser, UI and approved platform outputs. |
| 6 | PA-S04, PB-S04, PC-S04, PC-S05 | Separate recovery, projection, transport and runtime proof. |
| 7 | PB-S05, PC-S06 | Quality decision and isolated cloud drill. |

### Developer orchestration

Each developer coordinates one lane. Choose **four developers by default** or agree on the five-developer transfer below before assigning issues. Open the lane plan and paste its kickoff into a coordinator session in this repository. The issue is the unit of work, not the whole lane.

| Coordinator | Start here | First input | Deliver to |
|---|---|---|---|
| [D1: evaluation and visual evidence](developers/d1-evidence.md) | #69 | Q2 approved draft, policy and corpus | D3 gets HTTP fixtures; all lanes get the baseline; UI gets RegionV1 |
| [D2: delivery and recovery](developers/d2-delivery.md) | #77 | D1 baseline | D4 gets cache contracts; D3 gets receipts, recovery and alert evidence |
| [D3: ingress and Azure](developers/d3-cloud.md) | #67 | D1 replay kit | D1 gets ingress; D4 gets protected environment references |
| [D4: integration](developers/d4-integration.md) | #92 | D1 baseline | D2/D3 get metrics; D2 gets leases; D1 gets UI; D3 gets runtime proof |
| [D5: optional Angular preview](developers/d5-preview.md) | #84 | Explicit transfer from D4 and D1's RegionV1 examples | D1 gets UI proof instead of receiving it from D4 |

**Five-developer transfer:** D5 takes #84 and #85 from D4. D4 takes #95 from D2, using D2's issue brief. No other ticket changes hands. Confirm both transfers with the affected developers before dispatch; never start duplicate sessions. If only the schema overlap is unsafe, keep the transferred owners but use the later intake and rehearsal slots.

#### Dispatch one ticket

1. **Read live state.** From the repository root, substitute the selected number in the example. Read the issue's acceptance criteria, scope, verification instructions, comments and every direct blocker. Check for an existing assignee, linked work or active session before opening another worktree.

   ```powershell
   $ticket = 69
   gh issue view $ticket --repo AhmedAbdElbary/Hemou --json number,title,state,assignees,body,comments,blockedBy,blocking
   gh pr list --repo AhmedAbdElbary/Hemou --state open --search "in:body #$ticket" --json number,title,headRefName
   git rev-parse HEAD
   ```

2. **Check readiness.** Compare `blockedBy.nodes` with the plan, checking `totalCount` for omitted items. Require a completed outcome, not just a closed issue: verify merged code on the agreed base, approved artifacts and decision evidence. Missing access, changed blockers, rejected decisions, missing evidence or competing ownership mean **stop and report**, not permission to improvise. A decision owner can prepare evidence in parallel; a worker cannot approve Q1-Q5. Pick another independently ready ticket in the same lane if available.
3. **Choose one worker.** Use **Helium** (`gemini-helium`) for bounded fixture, presentation, rule or documentation work with a frozen interface. Use **Hydrogen** (`gemini-4-hydrogen`) for cross-layer logic, concurrency, authorization, numerical transforms or deployment planning. The lane table recommends a starting model. If unavailable or the task outgrows Helium, stop the first writer and transfer its diff, evidence and remaining criteria to the approved replacement. Do not run competing implementations.
4. **Isolate and review.** Use a fresh issue worktree from the confirmed integration base, not an unrelated developer's branch. Confirm [shared-file ownership](#paths-and-merge-ownership) and the [engineering rules](#technology-and-engineering-rules). Have the worker propose its file list and tests before edits. The developer reviews scope and obtains required owner approvals. This guide does not authorize publishing, merging, owner decisions, credential access or cloud changes.

**Worker prompt** — fill every placeholder before sending. Supply the exact issue text and relevant approved decisions, not just a link or a reference to another session.

```text
Work only on AhmedAbdElbary/Hemou issue <number and stable ID> for <developer>.
Base: <branch and verified SHA>. Worktree: <isolated path>. Model: <selected model>.
Outcome and issue requirements: <goal, solution, all acceptance and Verify sections>.
Inputs: <completed blocker IDs, merged SHAs, approved fixtures/policy and digests>.
Scope: <lane row, allowed paths, exclusions, shared-file steward and downstream consumer>.
Read CONTRIBUTING.md and <relevant ADRs>. Compare assumptions with this checkout.
Return a minimal file/test plan first. Stop on scope conflicts or missing approvals.
Once authorized, implement only this slice with its regression tests and relevant docs.
Run <issue checks> once per affected revision. Report matched test counts, failures,
negative/recovery evidence, rollback and any unverified live criteria. Use public data.
Do not start the next issue, change the baseline, publish or perform live operations.
```

**Accept or return.** One designated worker runs the issue checks; reviewers reuse the same SHA-bound evidence instead of rerunning identical suites. Required CI and planned benchmark repeats still apply. A filter matching no tests is not proof. Compare the diff with every criterion, including recovery, then send defects back to the same worker. Do not declare a mock, local commit or unapproved deployment ready for dependent work.

**Handoff format:** `issue + owner | ready / blocked / needs review | base and result SHA | paths and artifact IDs | criterion -> command, count, result | rollback | remaining decision and owner | next recipient`. Include only sanitized evidence. On resume, refresh GitHub and the integration base rather than trusting a previous handoff.

### Four-developer schedule

**Start with [Q2](https://github.com/AhmedAbdElbary/Hemou/issues/62).** All [five owner decisions](#open-decisions) can proceed in parallel. Only Q2 blocks the first implementation ticket. Q1 must clear before the trusted comparison, Q4 before region work, Q3 before the delivery adapters and Q5 before any live apply.

**Shortest path under equal effort:** D1 has 14 dependent tickets, five through the baseline and nine through visual release. No schedule respecting those links can finish in fewer than 14 slots. After the baseline, 31 tickets remain; three developers could complete at most 27 in nine slots. The allocation below reaches the lower bound with **four developers**. A slot means one similarly sized ticket per developer, not a calendar estimate. It assumes timely approvals, interchangeable skills, isolated environments and reviews within each slot. Recalculate from remaining work when those assumptions change.

| Slot | **D1: critical path** | D2: delivery and reliability | D3: API and cloud | D4: metrics, cache, UI and intake |
|---|---|---|---|---|
| 1 | [#69 Replay kit](https://github.com/AhmedAbdElbary/Hemou/issues/69) | - | - | - |
| 2 | [#64 Filters](https://github.com/AhmedAbdElbary/Hemou/issues/64) | - | [#67 Proxy and API](https://github.com/AhmedAbdElbary/Hemou/issues/67) | - |
| 3 | [#68 Evidence](https://github.com/AhmedAbdElbary/Hemou/issues/68) | - | - | - |
| 4 | [#66 Integration](https://github.com/AhmedAbdElbary/Hemou/issues/66) | - | - | - |
| 5 | [#65 Baseline](https://github.com/AhmedAbdElbary/Hemou/issues/65) | - | - | - |
| 6 | [#83 Regions](https://github.com/AhmedAbdElbary/Hemou/issues/83) | [#77 Contracts](https://github.com/AhmedAbdElbary/Hemou/issues/77) | [#96 Environment](https://github.com/AhmedAbdElbary/Hemou/issues/96) | [#92 Metrics](https://github.com/AhmedAbdElbary/Hemou/issues/92) |
| 7 | [#82 Rendering](https://github.com/AhmedAbdElbary/Hemou/issues/82) | [#74 Producer](https://github.com/AhmedAbdElbary/Hemou/issues/74) | [#93 State and network](https://github.com/AhmedAbdElbary/Hemou/issues/93) | [#73 Cache](https://github.com/AhmedAbdElbary/Hemou/issues/73) |
| 8 | [#78 OCR](https://github.com/AhmedAbdElbary/Hemou/issues/78) | [#70 Relay](https://github.com/AhmedAbdElbary/Hemou/issues/70) | [#90 Modules](https://github.com/AhmedAbdElbary/Hemou/issues/90) | [#75 Leases](https://github.com/AhmedAbdElbary/Hemou/issues/75) |
| 9 | [#80 Encoder](https://github.com/AhmedAbdElbary/Hemou/issues/80) | [#76 Receipts](https://github.com/AhmedAbdElbary/Hemou/issues/76) | [#91 Apply](https://github.com/AhmedAbdElbary/Hemou/issues/91) | [#84 Preview](https://github.com/AhmedAbdElbary/Hemou/issues/84) |
| 10 | [#81 Storage](https://github.com/AhmedAbdElbary/Hemou/issues/81) | [#71 Role wiring](https://github.com/AhmedAbdElbary/Hemou/issues/71) | [#94 Service Bus](https://github.com/AhmedAbdElbary/Hemou/issues/94) | [#85 Overlays](https://github.com/AhmedAbdElbary/Hemou/issues/85) |
| 11 | [#79 Projection](https://github.com/AhmedAbdElbary/Hemou/issues/79) | [#72 Recovery](https://github.com/AhmedAbdElbary/Hemou/issues/72) | [#89 DLQs](https://github.com/AhmedAbdElbary/Hemou/issues/89) | [#100 Intake](https://github.com/AhmedAbdElbary/Hemou/issues/100) |
| 12 | [#87 Fusion](https://github.com/AhmedAbdElbary/Hemou/issues/87) | [#95 Alerts](https://github.com/AhmedAbdElbary/Hemou/issues/95) | - | [#97 Runtime](https://github.com/AhmedAbdElbary/Hemou/issues/97) |
| 13 | [#86 Paired runs](https://github.com/AhmedAbdElbary/Hemou/issues/86) | - | [#98 Cloud drill](https://github.com/AhmedAbdElbary/Hemou/issues/98) | - |
| 14 | [#88 Decision](https://github.com/AhmedAbdElbary/Hemou/issues/88) | - | [#99 Teardown](https://github.com/AhmedAbdElbary/Hemou/issues/99) | - |

**With a fifth developer:** assign the Angular pair (#84, #85) to D5 in slots 7-8. D4 takes #95 in slot 9, then #100 and #97 in 10-11. D3 moves #98 and #99 to 12-13. This frees the Azure environment one slot earlier without shortening the visual chain. Only overlap #81 and #100 if the schema steward reserves separate suffixes and serializes the ERD merge; otherwise retain the later intake and rehearsal slots. If Q5 stalls, continue local delivery, alerts and the full visual comparison without claiming cloud completion.

### Paths and merge ownership

| Parallel work | Separate edit paths | Handoff or collision to avoid |
|---|---|---|
| Evaluation and ingress | D1: `App/Conversation`, `App/Retrieval`, `App/Evaluation`; D3: `API/Endpoints`, `docker/caddy` | Freeze examples in #69. D3 uses stubs, D1 binds real services in #66. Only the integrator edits `API/Program.cs` and CI. |
| Broker, cache and vision | D2: `Infra/Outbox`, `Infra/Knowledge/Ingestion`; D4: `Infra/Caching`, `Infra/Backplane`; D1: `src/Hemou.ParseWorker`, `Infra/Knowledge/Parsing` | `CachingServiceRegistration` currently rejects retrieval caching in split roles. Prove revocation before changing that guard. Coordinate `RetrievalServiceRegistration`, which registers both embedding cache and projection writer. |
| Projection, intake and UI | D1: `App/Knowledge/DocumentChunkIndexingService.cs`, `Infra/Retrieval`; D4: intake command and endpoint; UI: `web/src/app/features/chat/citation-chips` and `features/preview` | Use #83 examples for UI. D2 owns `KnowledgeIngestionServiceRegistration` and worker role checks; projection and intake must not edit worker registration. Reserve migration order for receipts, regions and intake. |
| Cloud, telemetry and drills | D3: `deploy/terraform`, transport binding and protected workflow; metrics: `Infra/Observability`, `infra/otel`, `docker/observability`; D4: Function project | #92 publishes the metrics contract. D2 consumes it for rules and D3 for DLQs. One editor merges `.slnx`, package pins and startup. Isolate #86 from fault injection and keep one authorized state writer. |

Never change the frozen benchmark to unblock a branch. Use separate worktrees and overlays; one editor integrates Compose root changes. Recheck the next free DbUp suffix after rebase. Never renumber an applied migration. Test empty and upgraded databases, backup recovery and backward compatibility.

## Benchmark and release evidence

Use an original public CC0 synthetic drawing pair, rotated scan, standalone image, table questions, unanswerable controls and denied-access controls. Freeze source licenses, bytes, hashes, case IDs, expected revisions and labeled boxes **before** ingestion. Keep one-to-one case IDs and publish denominators.

**Two comparisons answer different questions.** Phase I proves a known regression can fail and a repair can pass. Phase B repeats the text-only configuration on the candidate SHA before enabling vision to isolate unrelated changes. Hold corpus, questions, ACLs, top-k, seeds, model/judge versions, pricing basis, host and cache policy fixed except for the feature under test. Rebuild isolated indexes. Record digests, hardware, cold/warm state, three repeats, failures and the raw paired export for public fixtures only. If drift invalidates pairing, publish both controls and obtain approval for a new matched baseline; never replace the original silently.

Measure correct revision over eligible cases. A region hit requires the correct document, revision and page **and** intersection-over-union >=0.5 with the labeled box. Missing evidence is a miss; unavailable telemetry is not zero. Use EvalGate v1 for text/retrieval scoring and deterministic Hemou geometry/revision checks keyed to the same export. Do not wait for `EG-P5-S05` visual judging; preserve the export for later calibrated evaluation.

| Run | SHA / run ID / n | Recall / faithfulness | Revision / region hits | p50 / p95 | Tokens / reported USD | Failures |
|---|---|---|---|---|---|---|
| Approved pre-B | Pending | Unmeasured | Unmeasured | Unmeasured | Unmeasured | Unmeasured |
| Candidate, vision off | Pending | Unmeasured | Unmeasured | Unmeasured | Unmeasured | Unmeasured |
| Candidate, vision on | Pending | Unmeasured | Unmeasured | Unmeasured | Unmeasured | Unmeasured |

**Proposed gate, subject to Q2:** no ACL leak or wrong-current-revision answer on labeled controls; region hit rate improves over the matched text control; EvalGate's frozen policy passes. Example policy only: faithfulness drop <=0.03, recall >=0.80, p95 <=1.2x baseline and approved token/cost caps. Missing mandatory scores cannot pass. A failed comparison is useful evidence, not permission to enable vision.

## Risks and responses

| Trigger | Response |
|---|---|
| Caddy serves SPA HTML, scope fails or required usage is missing | Block PI-S04. Verify ingress, provider and trace; never invent counts. |
| Broker and polling race | Treat events as wakes. Fence commits and test process death around confirmation and receipt. Inspect each dead-letter store separately. |
| A cache hit may be stale | Synchronize epoch and recheck ACLs. Bypass on uncertainty; revoke from another replica in the test. |
| Vision guesses dimensions | Keep the original crop and verified text. Confidence is not grounding. Review disagreements and exclude uncertain factual metadata. |
| Distribution terms conflict with policy | Block affected components under Q3/Q4, including native and transitive dependencies and weights. Keep existing profiles functional. |
| Managed database, mount or private inference differs from local | Verify extensions, storage semantics, backup/restore and model reachability before scale-out. Block cloud release on failure. |
| Cloud approval or budget is missing | Defer deployment. Bound replicas and retention, set expiry and budget alerts, assign teardown and verify deletion. Alerts are not spending caps. |

## Reproducible demo and packaging

Keep the default quickstart first. Link optional messaging, vision and Azure guides with resource requirements, model notices, source/license manifests, architecture, dashboard import, recovery and teardown. Publish only reproducible public evidence.

1. Show the pre-B missed callout, ingest Rev B and interrupt a worker.
2. Open current and historical highlights. Inspect paired PR deltas and the correlated trace.
3. Show a backlog alert, audited replay and recovery. Demonstrate local startup without cloud dependencies. Label optional, mocked and simulated segments explicitly.

## Ticket breakdown guidance

The [GitHub backlog](https://github.com/AhmedAbdElbary/Hemou/issues?q=is%3Aissue%20in%3Atitle%20HM-) is the execution record. Check live **Blocked by** relationships before starting; update the diagrams and schedule when prerequisites change. Keep parent IDs stable and append `-T01`, `-T02`, etc. Scope each child to a small independently reviewable change including tests and docs. Split M/L into at least two/three slices respectively. Separate producer, consumer and integration ownership where necessary.

| Field | Required content |
|---|---|
| Identity | Child ID, parent, user outcome, size, skill and reviewer |
| Scope | Allowed paths, excluded areas, governing ADR and shared-file steward |
| Input/output | Version, fixture, schema owner, flags and migration requirements |
| Scheduling | `depends_on`, `parallelizable_with`, wave and external artifact or decision ID |
| Acceptance | Given/When/Then positive, negative and recovery scenarios; command, expected result and evidence location |
| Delivery | Observability, documentation, rollback, labels and definition of done |

Translate parent edges into completion-ticket dependencies; join required branches before integration. Reject cycles, unknown IDs, concurrent writes and same-slot prerequisites. Children of the same parent can share a review wave but must occupy different slots if one blocks another. Use labels such as `project:hemou`, `phase:B`, `area:retrieval`, `wave:5`, `size:S`, `profile:local` or `profile:azure`. Link affected tickets to the owner decision with its question ID and unblock evidence. Do not resolve blockers by editing EvalGate, changing the draft or bypassing licensing.

## Open decisions

| ID / owner | Required decision and unblock evidence |
|---|---|
| [Q1 · #61](https://github.com/AhmedAbdElbary/Hemou/issues/61) / Hemou and EvalGate owners, before live integration | Identify the trusted bootstrap reference, failing and repaired pre-B SHAs, pinned Action release, scoped bearer provisioning and runner. Confirm provider usage reporting and monitored-mode budget. |
| [Q2 · #62](https://github.com/AhmedAbdElbary/Hemou/issues/62) / both owners, before fixture freeze | Approve public corpus, case labels, revision metadata keys, coordinate origin/units, optional-null handling, structured evidence limits and release thresholds. Reconcile contract gaps in both plans. |
| [Q3 · #60](https://github.com/AhmedAbdElbary/Hemou/issues/60) / Hemou owner, before dependency adoption | Identify compliant MassTransit, RabbitMQ and Redis versions or separately operated services, and confirm operator-provided Grafana integration. No implicit license exception. |
| [Q4 · #59](https://github.com/AhmedAbdElbary/Hemou/issues/59) / Hemou owner, before visual implementation | Approve renderer, VLM, joint encoder, licenses, CPU/GPU memory limits and the native table gate that would justify evaluating a fallback. |
| [Q5 · #63](https://github.com/AhmedAbdElbary/Hemou/issues/63) / Azure owner, before live provisioning | Authorize subscription, region, spend ceiling, expiry, protected apply identity, private inference endpoint and teardown owner. No live apply until approved. |

**Verification boundary:** source, configuration and GitHub dependency graph inspection. External Action and export readiness are assumptions. No build results, provider compatibility, benchmark improvement, cloud pricing, deployment or model performance are asserted.

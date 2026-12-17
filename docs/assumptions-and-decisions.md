# Milestone M1: Assumptions and Decisions

This document records every architectural, operational, and implementation assumption made during **Milestone M1 (Ingestion Core & Open File Model + DDD Refactor, `v0.2.0`)**.

- **Authoritative spec:** [docs/milestones/M001-ingestion-core-open-file-model.md](milestones/M001-ingestion-core-open-file-model.md)
- **How to review:** Each row captures the decision, rationale, alternatives considered, and downstream impact. Any assumption marked as a known gap or follow-up should be reviewed prior to tagging `v0.2.0` or starting M2.

---

## Assumptions & Decisions Register

| ID | Area | Assumption | Context / Rationale | Alternatives Considered | Impact |
| --- | --- | --- | --- | --- | --- |
| A-01 | Process | Branch feature/m1-ingestion-core-open-file-model created locally from e60c33e; Hydrogen coder works on its own worktree branch; Opus lead reviews and fast-forwards verified commits. | Isolates reviewable work; user forbade pushes/PRs. | Single shared branch | Nothing pushed to origin; PR/tag steps of QA-5 left to user. |
| A-02 | Architecture | Hemou.Application may reference Microsoft.Extensions.AI.Abstractions (plus Mediator.Abstractions, Logging/DI abstractions). | Provider-neutral MS abstraction; avoids re-wrapping streaming chat semantics and risking M0 regression in C0. | Own IChatModel port in Application | Domain/SharedKernel stay pure; vendor Ollama code stays in Infrastructure. |
| A-03 | Persistence | Per-context Postgres schemas (knowledge.*, retrieval.*) implement the spec's per-context schema/table-prefix convention while keeping spec table names. | Lets architecture tests inspect SQL/EF mappings per bounded context. | Table name prefixes | Queries must be schema-qualified. |
| A-04 | Architecture | Mediator.SourceGenerator 3.0.2 (MIT) referenced only by Hemou.Api composition root (and test hosts); Application references Mediator.Abstractions. | Source generator must run in the assembly that wires DI. | In-house mediator; MediatR v13+ (commercial, rejected) | None |
| A-05 | Architecture | UnitOfWorkBehavior only wraps commands implementing ITransactionalCommand; IUnitOfWork resolved lazily. | No DB existed in C0; streaming chat must not open a transaction. | Wrap all commands | Non-transactional commands do not get UoW semantics. |
| A-06 | Testing | Hemou.Api.Tests created in C0 (earlier than C1b) to hold AC-M1-14 regression tests; tests were run against original M0 code first. | Zero-behavior-change proof requires baseline tests before refactor. | Snapshot payloads only | None |
| A-07 | Validation | Command validation uses IValidatableCommand self-validation + ValidationBehavior throwing CommandValidationException mapped to ValidationProblem. | Keeps M0 400 payload identical; no extra validation dependency. | FluentValidation (Apache-2.0) | Validation rules live on command records. |
| A-08 | Architecture | Domain events published through a single non-generic DomainEventNotification(IDomainEvent) because Mediator.SourceGenerator 3.0.2 rejects open-generic notifications (MSG0005). | Source-generator limitation. | Generic DomainEventNotification<T> | Handlers switch on event type. |
| A-09 | Configuration | DatabaseOptions validates ConnectionStrings:Hemou with [Required]; UserSecretsId=hemou-api-dev; connection string removed from appsettings.json. | L6 fail-fast; secrets never committed. | Custom startup check | Developers must set user-secret or ConnectionStrings__Hemou. |
| A-10 | Ops | Ollama memory defaults in .env.example: MAX_LOADED_MODELS=2, NUM_PARALLEL=1, KEEP_ALIVE=5m, FLASH_ATTENTION=1, KV_CACHE_TYPE=q8_0; all HEMOU_*/OLLAMA_* compose vars use :? fail-fast (incl. image tag). | Fits ~4.8 GB CPU-only budget with chat + embedding model. | Keep defaults in compose | Compose refuses to start without a complete .env. |
| A-11 | Security | L2 client error messages are generic ("AI provider is unreachable.", "AI provider returned {status}.", "AI provider failed to respond."); endpoint URL no longer logged/returned. | PRD rule 7 (no internal details to clients). | Keep host but redact path | Intentional M0 contract change limited to ProblemDetails.detail text. |
| A-12 | Persistence | retrieval.chunks has no FK to knowledge.documents; consistency guaranteed by shared UoW transaction (Decision X1). | Cross-context FK would couple Retrieval to Knowledge tables. | Cross-schema FK with ON DELETE CASCADE | Projection writer must delete chunks explicitly. |
| A-13 | Persistence | tsvector generated from regconfig column fts_config (default english) so the generated expression is immutable. | text->regconfig cast is not immutable in generated columns. | Trigger-maintained tsvector | Per-chunk FTS config possible. |
| A-14 | SharedKernel | IHasDomainEvents interface implemented by AggregateRoot. | EfCoreUnitOfWork collects events from ChangeTracker without reflection. | Reflection over generic AggregateRoot<TId> | Small public SharedKernel addition. |
| A-15 | Persistence | Packages: Npgsql EF 10.0.0, Pgvector.EFCore 0.3.0, Pgvector 0.3.2, Dapper 2.1.100, dbup-postgresql 7.0.1 (all permissive). | Match .NET 10; permissive licenses. | EF migrations (rejected: DbUp is sole migrator) | Versions pinned. |
| A-16 | Persistence | IDbSession (public, Infrastructure) shares the EF Npgsql connection + transaction with Dapper writers. | X1 atomic Knowledge+Retrieval commit requires one transaction. | TransactionScope / separate connections | All writers in a command share one transaction. |
| A-17 | Persistence | DbUp journal in hemou_meta.schemaversions; startup migrations only when Hemou:Persistence:RunMigrationsOnStartup=true (Dev true, default false). | Keep context schemas clean; explicit opt-in outside Dev. | public journal; separate migrator CLI | Non-dev deploys must enable flag or run migrations explicitly. |
| A-18 | Storage | AWSSDK.S3 4.1.3 (Apache-2.0) for S3-compatible store; SeaweedFS (Apache-2.0) as reference target; unit-tested with DispatchProxy fake, no container in tests. | License policy forbids AGPL MinIO; keep test run light. | MinIO (AGPL, rejected); SeaweedFS container in tests | S3 path only unit-tested in M1. |
| A-19 | Storage | Local blob layout {root}/{hash[0..2]}/{hash}; temp-file + atomic move; hash validated before any path use. | Content addressing + path-traversal safety. | Flat directory | Dedup by file existence. |
| A-20 | Formats | Sniff head size Hemou:Formats:SniffHeadBytes=512; text/plain matched by declared extension (.mdâ†’Markdig, .txtâ†’PlainText); unknown text ext (.log) â†’ Unsupported(Unknown). | Plain text cannot be distinguished from Markdown by magic bytes. | Treat all text as plain text | Adding text formats requires config rules. |
| A-21 | Storage | Blob GC selects reference_count=0 rows FOR UPDATE SKIP LOCKED, deletes rows, commits, then deletes bytes (post-commit). | Bytes are not transactional; prefer re-collectable orphan files over orphan rows. | Delete bytes inside transaction | Rare orphan files possible after crash. |
| A-22 | Parsing | PdfPig 0.1.16 (Apache-2.0), Markdig 1.6.0 (BSD-2). | Permissive, pure-managed parsers. | iText (AGPL, rejected); Docnet/PDFium (native) | No OCR in M1; image PDFs â†’ NeedsOcr. |
| A-23 | Parsing | Header/footer detection: top/bottom band lines, digits normalized to #, repeated on >= HeaderFooterRepeatThreshold of pages, only when pageCount >= HeaderFooterMinPages (3). | Spec rule; page numbers vary per page. | ML layout analysis | Heuristic may miss varied headers. |
| A-24 | Parsing | Parse timeout is cooperative (linked CTS checked between pages); GuardedDocumentParser buffers up to MaxBytes in memory and fails over-size input. | PdfPig is synchronous; no process isolation in M1. | Out-of-process parser sandbox (later milestone) | A pathological single page could exceed the timeout. |
| A-25 | Parsing | Encrypted-PDF path handled (PdfDocumentEncryptedException â†’ Failed with safe message) but not covered by an automated test: PdfPig builder cannot emit encrypted PDFs. | Avoid committing binary fixtures of unknown provenance. | Commit an encrypted fixture | Manual verification only for encrypted PDFs. |
| A-26 | Architecture | Foreign-schema scanner in arch tests matches only SQL keyword context (FROM/JOIN/INTO/UPDATE/TABLE schema.table). | Avoid false positives on C# member access like code.Content. | Full SQL parser | Raw SQL with unusual syntax could evade the check. |
| A-27 | Chunking | Token estimate = ceil(chars/3.5) * (1 + 0.05 margin) via Hemou:Knowledge:TokenCounter. | Spec: chars/3.5 + safety margin; no tokenizer dependency. | Real tokenizer (tiktoken/HF) | Budgets are approximate. |
| A-28 | Chunking | GenericDocumentClassifier is pure Domain code returning "Generic"; ChunkingBudget VO duplicated in Knowledge and Retrieval Domain. | Seam for M2 classifier; avoids cross-context Domain dependency. | Shared VO in SharedKernel | Small duplication. |
| A-29 | Retrieval | Knowledge reads index profiles via IIndexProfileProvider / IndexProfileDescriptor contract DTO; EmbeddingBatchOptions lives in Retrieval Infrastructure. | Knowledge may depend only on Retrieval.Contracts. | Knowledge reads config directly | Clean context boundary. |
| A-30 | Retrieval | Projection replace = DELETE by document_id + INSERT all rows inside the ambient UoW transaction; all-zero or wrong-length vectors rejected. | X1 atomic swap; L1 parity. | Upsert/diff by ordinal | Simple; rewrites all chunks on change. |
| A-31 | Ingestion/Blob | `IngestionWorker` begins the per-document UoW before `IngestDocumentService` calls `PutAsync`; if the transaction rolls back, blob bytes may remain on disk without a `knowledge.blobs` row. | Content-addressed idempotent writes; filesystem/S3 I/O cannot participate in Postgres transaction rollback; re-ingest dedups to the same hash. | Two-phase staging dir; outbox for blob writes | Possible orphan bytes on rollback; a future disk-vs-DB sweep can reclaim. Low risk in M1. |
| A-32 | Ingestion/Worker | Each document is processed in its own UoW; job counters/heartbeat are updated in separate short transactions; MaxConcurrency=1 in M1. | Short transactions; simple crash resume and per-document failure isolation. | Single transaction per job; parallel document processing | A crashed job re-runs; unchanged docs are skipped with 0 embedding calls. |
| A-33 | Ingestion/Jobs | Jobs use a `lease_token` UUID (`0002_job_lease_token.sql`), a background renewal loop (`LeaseRenewalIntervalSeconds` < `StaleJobTimeoutSeconds`), and fenced SQL predicates (`WHERE id=@id AND lease_token=@token AND status='Running'`) across progress, completion, failure, and per-document commit (`VerifyLeaseInTransactionAsync`). Stale `Running` jobs are reclaimed via `FOR UPDATE SKIP LOCKED` with a new `lease_token`, and `Requeue` resets counters (per-attempt semantics: counters reflect the active/final attempt, where already-indexed unchanged files count as `Skipped`). | Prevents split-brain overwrites and duplicate counter inflation after crash recovery without an external scheduler. | Lease table; advisory locks; cumulative cross-attempt counters | A worker that loses its lease cancels immediately and cannot mutate the job or commit documents. |
| A-34 | SharedKernel/Principal | Principal.Parse accepts "kind:id" (user/group/role); unknown or missing kind falls back to Role with the full string as identifier. | Configured principals in appsettings are simple strings. | Throw on unknown kind | A typo like "grp:x" becomes role "grp:x" (still deny-by-default; must match exactly). |
| A-35 | Ingestion/Samples | samples/knowledge has 3 synthetic Markdown docs, a 2-page PdfPig-generated PDF and a fake tool.exe (text starting with MZ); dev source docs-dev uses group:engineering. | License-safe deterministic fixtures for smoke tests and AC demo. | Real public documents | No real IP; PDF is small and digital-only. |
| A-36 | Infrastructure packages | Microsoft.Extensions.Hosting.Abstractions 10.0.0 added to Infrastructure for BackgroundService; Mediator.SourceGenerator added to test projects to dispatch commands/queries in integration tests (Application.Tests references Infrastructure for that reason). | Worker hosting; tests need the generated mediator. | Host worker in Api project | None (MIT); test-only references. |
| A-37 | Security/Gate | EnableAdminEndpoints=true outside Development fails startup (InvalidOperationException); appsettings.Development.json enables it with DevelopmentPrincipals=[group:engineering]. | Spec: Development only; fail-fast prevents accidental exposure. | Silently skip mapping with a warning | Misconfigured non-dev deploys fail loudly. |
| A-38 | Security/ACL | Pre-M4 caller identity = configured DevelopmentPrincipals (no auth). Unauthorized/missing/deleted docs all return 404 to avoid existence leaks; empty principal list sees nothing. | Deny-by-default until real identity arrives in M4. | 403 for forbidden | Replace principal source in M4. |
| A-39 | API/Download | Download streams bytes through the API with stored detected MIME, attachment Content-Disposition (sanitized, RFC 5987) and X-Content-Type-Options: nosniff; blob hashes/paths never exposed. | NFR-SEC-3: never expose the blob store. | Pre-signed S3 URLs | Bandwidth passes through the API; fine at M1 scale. |
| A-40 | API/Health | GET /api/health always mapped; Healthy/Degraded â†’ 200, Unhealthy (DB down) â†’ 503; components DB, pgvector, AI, blob store, worker, queue depth; no exception text or secrets. | AC-M1-10 health reporting with safe output. | ASP.NET HealthChecks UI format | Orchestrators should treat only 503 as down. |
| A-41 | Library/Query | Library list: page size bounded by LibraryQueryOptions.MaxPageSize; sort whitelist (updatedAt desc default); search is ILIKE on file name/title with escaped wildcards. | Safe dynamic sorting without SQL injection. | Full-text search on title | Sufficient for M1 browsing. |
| A-42 | Ingestion/Reprocess | IsOutdated is the single source of truth for reprocess jobs: OnlyOutdated=false marks all source docs outdated; worker processes outdated + Unsupported/NeedsOcr/Failed docs only. Failed re-ingestion deletes stale chunks. | Prevents stale chunks and unneeded re-embedding. | Store a job-level filter | Failed docs drop out of retrieval until fixed. |
| A-43 | Web | Library/Jobs are lazy-loaded standalone routes (/library, /jobs); jobs polling interval from environment.jobsPollIntervalMs (3000 ms), only while a job is Queued/Running; 404 from gated APIs shown as "endpoints disabled or not accessible". | No hardcoded settings; graceful UX when admin endpoints are off. | SSE job progress | Small polling load; replace with push later. |
| A-44 | Release | v0.1.0 tag at 00c4601 created locally only (no push per instructions); publishing the remote tag + GitHub Release is a documented follow-up in CHANGELOG. | Operating constraint: never push to origin. | Push tag | User must push the tag/release manually. |
| A-45 | CI | .github/workflows/ci.yml is reviewed and its steps run locally, but cannot be proven green on GitHub without a push. | No push allowed. | Run with act | First PR run is the real verification. |
| A-46 | Web/CI | Added `"lint": "tsc --noEmit"` to `web/package.json` using existing TypeScript compiler instead of adding ESLint dependencies. | Keeps `web/` zero new npm deps while giving CI a real type-check lint gate. | Install `@angular-eslint/*` | Style-only lint rules deferred; strict TS compilation enforced in CI. |
| A-47 | Ops/Docker | `web/Dockerfile` uses `nginxinc/nginx-unprivileged:1.31-alpine` on port 8080; `api` healthcheck uses `bash -c 'echo > /dev/tcp/127.0.0.1/8080'` (no `curl` in `aspnet:10.0`). | Non-root containers without installing extra packages into runtime images. | Install `curl` in `Dockerfile` | Both containers run unprivileged with working Compose healthchecks. |
| M6-A1 | Audit/Sequence | `audit.audit_entries.sequence_number` uses explicit `head + 1` under `pg_advisory_xact_lock` instead of `BIGSERIAL` (ADR 0010). | `BIGSERIAL` gaps on rollback would make deletion detection ambiguous. | `BIGSERIAL` | Strictly contiguous `0..N` chain from genesis. |
| M6-A2 | Audit/Authz | Audit and Evaluation endpoints require `Admin` (`RequireAdmin`); `Auditor` role is omitted from v1 to avoid unseeded drift from `FR-ID-2`. | Matches Keycloak v1 role catalogue (`Reader`, `Engineer`, `DocumentController`, `Approver`, `Admin`). | Add unseeded `Auditor` role | Non-Admin roles receive `403`. |
| M6-A3 | Observability | Pinned OTel GenAI semconv `v1.36.0` (experimental) via `Microsoft.Extensions.AI` `11.0.1` `UseOpenTelemetry()`, `CaptureGenAiContent=false` default, plus `SensitiveDataScrubbingProcessor` and `SensitiveLogScrubbingProcessor`. | Zero prompt/document/JWT leakage in telemetry; new OTel SDK/exporter/instrumentation packages are `1.21.0` (Apache-2.0), with `OpenTelemetry.Api 1.18.0` resolving transitively in Infrastructure/tests. | Custom ActivitySource | Ready for Collector / Aspire Dashboard. |
| M6-A4 | Evaluation | `eval/golden-dataset.json` (52 questions) + `eval/fixtures/frozen-embeddings.json` + `eval/fixtures/m2-sample-spec.pdf`; `Unmeasured` never reported as `Passed`; `llama3.2:3b` rubric judge marked `Diagnostic`. | Deterministic PR `eval-smoke` CI gate without Ollama. | Live LLM in PR CI | Fast, reproducible quality gate. |
| M6-A5 | Licensing | Inherited permissive licenses in NuGet/npm lockfiles (`PostgreSQL`, `BlueOak-1.0.0`, `MIT-0`, `CC0-1.0`, `CC-BY-3.0`, `CC-BY-4.0`; zero AGPL/commercial) are approved alongside `MIT`/`Apache-2.0`/`BSD`/`ISC`. | `Npgsql` (PostgreSQL) and `web/package-lock.json` (unchanged in M6) carry these permissive OSI/creative-commons licenses. | Replace Npgsql or rewrite lockfile | Full dependency inventory remains compliant. |
| A-48 | Security/CI | `.github/workflows/ci.yml` downloads MIT-licensed `gitleaks` CLI `v8.30.1` (`linux_x64.tar.gz`) and verifies SHA-256 (`551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb`) instead of `gitleaks/gitleaks-action@v2`. | `gitleaks-action@v2` carries a commercial EULA; MIT CLI has no commercial restriction. Verified locally with `gitleaks v8.30.1` across 85 commits (0 leaks). | Commercial action; TruffleHog | Requires periodic version/checksum bump via Dependabot or manual update. |
| A-49 | Licensing | `xunit.abstractions` (Apache-2.0) and `Npgsql` (PostgreSQL License, permissive OSI-approved) are accepted dependencies. | Confirmed permissive licenses compatible with Apache-2.0. | N/A | Compliant with repository licensing policy. |
| A-50 | Chunking | `StructureAwareChunker` splits oversized whitespace-free words via binary-search slicing bounded by `ITokenCounter` so no chunk ever exceeds `MaxTokens`. | Prevents single long tokens (e.g., base64/URLs/unbroken strings) from violating embedding context limits. | Truncate oversized words | Content is preserved losslessly across consecutive chunks. |
| A-51 | Events | `DocumentIndexingCompleted` is published post-commit from `IngestionWorker` only after a successful commit with `ChunkCount > 0` (never on rollback or unchanged `Skipped` files). | Downstream consumers only observe committed, non-empty index updates. | Publish inside `IngestDocumentService` before commit | Guarantees no phantom events on UoW rollback. |
| M7-A1 | Licensing / Parsing | Permissive-license-only policy (`MIT`, `Apache-2.0`, `BSD`, `MS-PL`) enforced for active parsers; `.msg` files are stored at L0 (not parsed) because the only `.msg` reader pulled MPL-licensed transitive dependencies (`OpenMcdf` `MPL-2.0` / `UTF.Unknown` `MPL-1.1`), unless an explicit exception is approved. | Zero copyleft risk in core parsing pipeline (ADR 0011). | Parse `.msg` with `MsgReader` | `.msg` attachments remain safely downloadable at L0. |
| M7-A2 | Storage | M7 reuses M1's `S3BlobStore` and `Hemou:BlobStore` configuration on **SeaweedFS** (`Apache-2.0`, `--profile s3`); MinIO (`AGPL-3.0`) is never used. | Avoids duplicate storage abstractions and AGPL dependencies. | New storage adapter; MinIO | Zero code changes to swap LocalFS ↔ S3. |
| M7-A3 | Admin UI | `/admin` is lazy-loaded via `loadComponent` and guarded by `roleGuard(['Admin'])`, integrating with M6 `/audit` and `/evaluation` links; AI provider secrets are write-only `secretRef` names (`hasSecret` badge only). | Prevents unauthorized bundle loading and secret exposure in browser DevTools. | Eagerly loaded admin routes | Non-Admin users cannot access `/admin`. |
| M7-A4 | Security Docs | M7 backend Phase B security test class names not yet finalized during parallel development were marked `TBD-verify` in `docs/security.md` and reconciled by the M7 Lead at the merge gate to the real test classes (`SecurityHeadersAndRateLimitTests`, `AdminEndpointsTests`, `PromptInjectionRedTeamTests`, `AdminOutboxTransactionTests`, `ResilienceAndCachingTests`). | Parallel Stream 1 (frontend/docs) & Stream 2 (backend) execution. | Omit test names | Lead reconciles exact xUnit test names at merge gate. |
| M8-A1 | SoftwareKnowledge / Git | `GitRepositoryConnector` uses a hardened bounded `git` CLI subprocess (hooks/filters/LFS/submodules/credential helpers disabled, global/system config ignored, bare repo `git cat-file --batch`, partial fetch with bounded fallback, quotas/deadlines) instead of `LibGit2Sharp`. | Full control over partial-fetch flags, process timeouts, and untrusted-repo isolation without native libgit2 binding issues. | `LibGit2Sharp` | Requires `git` CLI on host; security invariants covered in `Hemou.Security.Tests`. |
| M8-A2 | Security / Testing | Track B malicious-repository and repository-ACL leak tests live in `Hemou.Security.Tests` alongside existing M4/M7 security suites. | Consolidates all security regression gates in one test project. | Separate `SoftwareKnowledge.Security.Tests` assembly | Single security test command covers both Track A and Track B. |
| M8-A3 | Events / Contracts | Outbox integration events between `SoftwareKnowledge` and `Retrieval` are named `CodeUnitIndexedV1`, `CodeUnitRemovedV1`, and `RepositoryAclChangedV1` (replacing the earlier draft name `CodeUnitReadyForIndexing`). | Versioned `V1` event contracts match M6 outbox conventions and distinguish index/remove/ACL-only propagation. | `CodeUnitReadyForIndexing` | `docs/domain-model.md` updated to match. |
| M8-A4 | Retrieval / Code Profile | `code` index profile supports its own embedding model and dimensions (e.g., `768` dims vs `docs` `1024` dims) with strict per-profile dimension isolation on both index and query. | Code-specialized embedding models often use 768 dimensions while docs uses `qwen3-embedding:0.6b` (1024). | Force single global dimension | Mixed-profile queries and indexing enforce profile-specific vector lengths. |
| M8-A5 | Storage / Snapshots | Offline immutable commit snapshots are stored under `Hemou:CodeKnowledge:SnapshotRoot` outside the `Knowledge` blob store. | Keeps `SoftwareKnowledge` independent of `Knowledge` tables/stores and preserves `repo/path:Lx-Ly@commit` previews after file edits or deletions. | Store snapshots in `knowledge.blobs` | Snapshot cleanup/retention managed independently by `SoftwareKnowledge`. |
| M8-A6 | Retrieval / ACL Ordering | Code chunk ACLs are guarded by a monotonic repository `acl_version` carried in `CodeUnitIndexedV1`/`RepositoryAclChangedV1` and tracked in `retrieval.code_repository_acls`; stale events never downgrade the latest applied ACL. | Outbox delivery is at-least-once and may reorder retries, so a delayed index event must not restore a revoked principal. | Trust per-event `AllowedPrincipals` snapshots | One extra projection table in `retrieval`; no cross-schema FK. |

---

## Architecture & Bounded-Context Diagrams

### 1. Layered Architecture & Bounded Contexts

```mermaid
flowchart TB
    Api[Hemou.Api<br/>Composition Root Â· Endpoints Â· Health]
    subgraph Infra[Hemou.Infrastructure]
        IK[Knowledge<br/>Storage Â· Formats Â· Parsing Â· Chunking Â· Ingestion Â· Queries]
        IR[Retrieval<br/>BatchEmbeddingService Â· PostgresRetrievalProjectionWriter]
        IP[Persistence & Health<br/>DbUp Â· HemouWriteDbContext Â· EfCoreUnitOfWork Â· SystemHealthService]
    end
    subgraph App[Hemou.Application]
        AK[Knowledge<br/>Commands Â· Queries Â· IngestDocumentService]
        ARC[Retrieval.Contracts<br/>IRetrievalProjectionWriter Â· IBatchEmbeddingService Â· IIndexProfileProvider]
        AC[Conversation<br/>StreamChatReplyCommand]
    end
    subgraph Dom[Hemou.Domain]
        DK[Knowledge<br/>Document Â· StoredBlob Â· IngestionJob Â· Parsing Â· Formats Â· Chunking]
        DR[Retrieval<br/>IndexProfile Â· ChunkLocator Â· ChunkProjection]
    end
    SK[Hemou.SharedKernel<br/>Entity Â· AggregateRoot Â· Result Â· Principal Â· AccessControlList]

    Api --> App
    Api --> Infra
    IK --> AK
    IK --> ARC
    IK --> DK
    IR --> ARC
    IR --> DR
    AK --> ARC
    AK --> DK
    App --> SK
    DK --> SK
    DR --> SK
```

### 2. Per-Document Ingestion Sequence (Decision X1)

```mermaid
sequenceDiagram
    participant W as IngestionWorker
    participant U as EfCoreUnitOfWork
    participant S as IngestDocumentService
    participant B as IBlobStore
    participant F as Sniffer / FormatRegistry
    participant P as IDocumentParser
    participant C as ChunkerRegistry
    participant E as IBatchEmbeddingService
    participant D as IDocumentRepository
    participant R as IRetrievalProjectionWriter
    participant M as IDomainEventDispatcher

    W->>U: BeginAsync()
    W->>S: IngestFileAsync(file, source)
    S->>B: PutAsync(stream) [SHA-256]
    S->>F: SniffAsync + Resolve(ext, mime, size)
    alt Supported
        S->>P: ParseAsync(stream)
        S->>C: Chunk(parsedDoc, budget, title)
        S->>E: EmbedAsync(texts, profile)
        S->>D: Add/Update Document (knowledge.documents)
        S->>R: ReplaceDocumentChunksAsync(docId, chunks, acl)
        W->>U: SaveChangesAsync() + CommitAsync()
        alt Commit Succeeded
            W->>M: DispatchAsync(domainEvents)
        else Error / Projection Failure (X1 Rollback)
            W->>U: RollbackAsync()
            Note over D,R: Neither knowledge.documents nor retrieval.chunks modified
        end
    else Unsupported / Denied
        S->>D: StoreAtL0 + MarkUnsupported
        S->>R: DeleteDocumentChunksAsync(docId)
        W->>U: SaveChangesAsync() + CommitAsync()
    end
```

### 3. State Machines (`IngestionJob` and `Document`)

```mermaid
stateDiagram-v2
    [*] --> Queued: IngestionJob.Create()
    Queued --> Running: Claim(workerId)
    Running --> Queued: Requeue() on stale heartbeat
    Running --> Completed: Complete()
    Running --> Failed: Fail(safeMessage)
```

```mermaid
stateDiagram-v2
    [*] --> L0_Pending: StoreAtL0()
    L0_Pending --> L0_Unsupported: MarkUnsupported()
    L0_Pending --> L0_NeedsOcr: MarkNeedsOcr()
    L0_Pending --> L1_Parsed: MarkParsed()
    L1_Parsed --> L2_Indexed: MarkIndexed()
    L0_Pending --> Failed: MarkFailed()
    L1_Parsed --> Failed: MarkFailed()
    L0_Unsupported --> L1_Parsed: Reprocess -> MarkParsed()
    L0_NeedsOcr --> L1_Parsed: Reprocess -> MarkParsed()
    Failed --> L1_Parsed: Reprocess -> MarkParsed()
    L2_Indexed --> Deleted: MarkDeleted()
```

---

## Known Gaps & Follow-Ups

1. **No remote push / CI execution yet (`A-01`, `A-44`, `A-45`):** Local git branches and tags (`v0.1.0` at `00c4601`) have not been pushed to `origin`, so `.github/workflows/ci.yml` has not run on GitHub Actions yet.
2. **Encrypted PDF test coverage (`A-25`):** `PdfPigDocumentParser` handles `PdfDocumentEncryptedException` and returns a safe failure message, but `PdfPig`'s `PdfDocumentBuilder` cannot emit encrypted PDFs, so that branch is not exercised by an automated test.
3. **S3 provider integration (`A-18`):** `S3BlobStore` is unit-tested against a `DispatchProxy` fake `IAmazonS3`; live SeaweedFS integration testing is deferred.
4. **Orphan blob bytes on rollback (`A-21`, `A-31`):** `PutAsync` writes blob bytes before the DB transaction commits, and `BlobGarbageCollector` deletes bytes post-commit. Rare orphan files on disk can be reclaimed by a future disk-vs-DB sweep.

---

## Milestone M2: Assumptions and Decisions

### Assumptions & Decisions Register

| ID | Assumption / Decision | Rationale | Impact | Source |
| :--- | :--- | :--- | :--- | :--- |
| `M2-A1` | PdfPig embeds non-deterministic `/ID` and date metadata in PDF trailers even with `IncludeDocumentInformation = false` | Determinism tests normalize `/ID`, `/CreationDate`, and `/ModDate` while comparing all content and non-PDF files byte-for-byte | Deterministic corpus verification in CI without flaky trailer diffs | Hydrogen |
| `M2-A2` | Migration `0003` uses `ADD COLUMN IF NOT EXISTS` for `documents.extractor_version`, `documents.is_outdated`, `chunks.document_type`, `chunks.is_current_revision` | M1 `0001` pre-created those columns as M2 hooks | Idempotent migration across clean and M1-upgraded DBs | Hydrogen |
| `M2-A3` | `CorpusGeneratorOptions.ReferenceDate` defaults to fixed `2026-06-01` (never `DateTime.Now`) | Ensures certificate expiry fixtures (valid vs expiring within 30 days) remain deterministic | Reproducible corpus manifests and tests | Hydrogen |
| `M2-A4` | `Generic` type has `FilenameRegex` rule `\.(md\|markdown\|txt)$` evaluated after domain types in `RuleBasedClassifier` | Plain Markdown/text files should index as `Generic` without routing to `NeedsReview` | Ambiguous PDFs still route to `NeedsReview`, while `.md`/`.txt` index cleanly | Hydrogen |
| `M2-A5` | `DrawingChunker` emits `title-block`, `notes`, `bom`, and `revision-table` chunks with normalized `0..1` bboxes | Supports US-1 "what changed" and PDF region highlighting | Exact chunk locators in `retrieval.chunks` | Hydrogen |
| `M2-A6` | `ReviewItem` aggregate + `EfReviewItemRepository` persisted during C5 ingestion | Allows low-confidence/unrecognized-revision ingestion to record pending items immediately | Unified review persistence across ingestion and review queue | Hydrogen |
| `M2-A7` | `DocumentChunkIndexingService` extracted in `Hemou.Application.Knowledge` | Shared by `IngestDocumentService` and `SubmitReviewDecisionHandler` to avoid duplicating chunk/embed/project logic | Guarantees identical chunking and Decision X1 projection behavior | Hydrogen |
| `M2-A8` | `IRetrievalChunkReader` in `Application.Retrieval.Contracts` implemented by `PostgresRetrievalChunkReader` | Preserves strict bounded-context SQL schema isolation (`Knowledge` never queries `retrieval.chunks`) | Satisfies `PersistenceSchemaConventionTests` | Hydrogen |
| `M2-L1` | Integration branch `feature/m2-document-intelligence` fast-forwarded from verified coder SHAs | Keeps clean linear milestone history and isolated phase gates | Auditable per-phase commits | Lead |
| `M2-L2` | M1 documents without a `revision_group_id` default to `is_current_revision = true` | Prevents existing M1 documents from disappearing from default current-only library queries | Backward-compatible library queries | Lead |
| `M2-L3` | Single-current-revision DB guard is a `DEFERRABLE INITIALLY DEFERRED` exclusion constraint (`ex_documents_single_current` via `btree_gist`) | EF Core orders same-table `UPDATE`s by PK, which would violate a non-deferrable partial unique index when flipping current | Safe revision flips inside a transaction while rejecting two current docs at commit | Lead |
| `M2-L4` | LLM region fallback grounding requires contiguous whole-token sequence match AND field validator pass | Raw substring match allowed `"A"` to match `"ARRANGEMENT"` and `"1234"` to match `"1234-ME-DWG-001"` | Eliminates partial-token hallucinations | Lead |
| `M2-C1` | `ExtractionMethod.HumanCorrection` uses nullable `bbox` / page dimensions when a human adds a missing field | Avoids storing fabricated coordinates for fields that were never extracted from a PDF region | Accurate UI overlay behavior | Lead / Hydrogen |
| `M2-C2` | `pdfjs-dist` worker (`pdf.worker.min.mjs`) is bundled locally into `/assets` via `angular.json` | Offline-first requirement (`NFR-PORT-1`): zero CDN or external URLs in `web/src` | Works in air-gapped deployments | Lead / Hydrogen |
| `M2-C3` | Pre-M4 reviewer identity is derived server-side from `DevelopmentPrincipals[0]` (`ReviewEndpoints.ResolveReviewerPrincipal`), ignoring any client-supplied reviewer | Prevents caller spoofing of `ReviewItem.Reviewer` / `ExtractedField.CorrectedBy`; swapped for OIDC principal in M4 | Tamper-resistant audit attribution pre-M4 | Lead / Hydrogen |
| `M2-C4` | `SubmitReviewDecisionHandler` unconditionally rebuilds chunks/embeddings for `Accept`, `Correct`, and `Reject`, and throws on unsupported/unparsed documents | Keeps Knowledge metadata and Retrieval chunks strictly in sync in one UoW (Decision X1); throws roll back failed rebuilds | Zero metadata-to-chunk divergence | Lead / Hydrogen |
| `M2-C5` | Identity-field corrections lock both old and new revision identity keys in sorted ordinal order and recompute the old group's `current_document_id` | Prevents deadlocks and ensures the old group hands current status to its best remaining sibling (or `null`) | Consistent `revision_groups`, `documents`, and `chunks` across group moves | Lead / Hydrogen |
| `M2-C6` | `SubmitReviewDecisionHandler` keeps `Document.Status == NeedsReview` until `HasOtherPendingAsync` is false | Prevents a document with multiple pending review items from flipping to `Indexed` after resolving only one item | Accurate `NeedsReview` queue status | Lead / Hydrogen |
| `M2-A9` | Lock hierarchy: ingest/reprocess parse/classify/extract/embed in memory, then call `AcquireRevisionLocksAsync` + `ReloadFreshAsync` (rebuilding projections if human-corrected fields changed); review decisions lock FIRST before parsing/embedding | Prevents `40P01` deadlocks and ensures concurrent human review corrections + replaced blobs/ACLs are never lost after lock acquisition | Zero deadlocks and zero stale-field regressions under concurrent reprocess/review | Lead / Hydrogen |
| `M2-A10` | `DeleteMissingDocumentAsync` acquires the group lock, deletes doc + chunks, and calls `RecomputeGroupAfterDeletionAsync` | Deleting the current revision otherwise orphaned `revision_groups.current_document_id` and left survivors non-current | Automatic promotion of highest recognized survivor (or `NULL` when last member is deleted) | Lead / Hydrogen |

### Context & Flow Diagrams

#### 1. Layered Classification â†’ Extraction â†’ Review Flow

```mermaid
flowchart TD
    PD[ParsedDocument] --> CLS1[RuleBasedClassifier]
    CLS1 -->|Match >= Threshold| EXT1[ZoneTemplateExtractor]
    CLS1 -->|Miss| CLS2[FeatureScoringClassifier]
    CLS2 -->|Score >= Threshold| EXT1
    CLS2 -->|Miss| CLS3[LlmFallbackClassifier<br/>Temp 0, Char Cap, Delimiters]
    CLS3 --> EXT1
    EXT1 --> EXT2[Spec / Cert / LabelPosition]
    EXT2 --> VAL[FieldValidatorRegistry]
    VAL -->|Missing Required| LLM[LlmRegionFallbackExtractor<br/>Whole-Token + Validator Grounding]
    LLM --> GUARD{All Valid & Above Threshold?}
    VAL --> GUARD
    GUARD -->|No| REV[Create Pending ReviewItem + Status: NeedsReview]
    GUARD -->|Yes| OK[Status: Indexed]
```

#### 2. Revision Advisory-Lock + Decision X1 Same-UoW Sync Sequence

```mermaid
sequenceDiagram
    participant S as IngestDocumentService
    participant R as RevisionGroupingService
    participant DB as PostgreSQL (knowledge.*)
    participant P as IRetrievalProjectionWriter (retrieval.*)
    participant U as EfCoreUnitOfWork

    S->>U: Active Transaction
    Note over S: Parse, Classify, Extract, Embed IN MEMORY first
    S->>R: AcquireRevisionLocksAsync(doc, candidateKey)
    R->>DB: SELECT pg_advisory_xact_lock(hashtextextended(key, 0)) [sorted]
    S->>P: ReplaceDocumentChunksAsync(docId, chunks, acl)
    S->>R: GroupAndSyncRevisionAsync(doc)
    R->>DB: Load/Create RevisionGroup + Members
    R->>DB: RevisionGroup.AssignCurrent(winnerId) + SetRevisionStatus(...)
    R->>P: UpdateRevisionStatusAsync(supersededIds, false)
    R->>P: UpdateRevisionStatusAsync([winnerId], true, docType)
    S->>U: SaveChangesAsync() + CommitAsync() [releases xact locks]
    Note over DB,P: Ex_documents_single_current checked at commit; rollback reverts both schemas
```

#### 3. Review Correction â†’ Atomic Single-Document Rebuild Sequence

```mermaid
sequenceDiagram
    participant API as POST /api/review/items/{id}/decision
    participant H as SubmitReviewDecisionHandler
    participant Doc as Document + ReviewItem
    participant Rev as RevisionGroupingService
    participant Idx as DocumentChunkIndexingService
    participant P as IRetrievalProjectionWriter
    participant U as EfCoreUnitOfWork

    API->>H: Send(SubmitReviewDecisionCommand)
    H->>Doc: Verify Document ACL (404 if denied)
    H->>Doc: ReviewItem.Resolve + ApplyHumanFieldCorrection
    opt Revision or Identity Field Corrected
        H->>Rev: GroupAndSyncRevisionAsync(doc)
    end
    H->>Idx: ChunkEmbedAndProjectAsync(doc, parsedDoc)
    Idx->>P: ReplaceDocumentChunksAsync(docId, newChunks, acl)
    H->>U: SaveChangesAsync() + CommitAsync()
```

---

## Milestone M5: Assumptions and Decisions

Authoritative spec: [docs/milestones/M5-workflows-approvals.md](milestones/M5-workflows-approvals.md) · ADR: [docs/adr/0009-agent-framework-workflows-and-approval-gates.md](adr/0009-agent-framework-workflows-and-approval-gates.md).
Note: `docs/db/erd.md` is **not** edited by M5; the persistent Neon ERD session syncs migration `0009_workflows_and_approvals.sql` post-audit.

| ID | Assumption / Decision | Rationale | Impact | How to Revisit |
| :--- | :--- | :--- | :--- | :--- |
| `M5-A1` | Mock write routes follow M4 convention (`POST /change-requests`, `PATCH /work-orders/{id}`, `GET /work-orders/{id}`) rather than `/api/...`. | Consistency with existing GET routes and `MockInternalApiClient`. | No route-prefix churn. | Add `/api` prefix or route aliases if Mock API is fronted by a gateway. |
| `M5-A2` | Durable Mock store uses `Microsoft.Data.Sqlite` (`10.0.15`, MIT; bumped from `10.0.0` to avoid NU1903 GHSA-2m69-gcr7-jv3q on `SQLitePCLRaw.lib.e_sqlite3` `2.1.11`), seeded from `MockEnterpriseCatalog` on first run; mutation + idempotency commit in a single transaction. | Atomic mutation + idempotency across Mock restarts without an extra container. | Single-node SQLite file (`MockInternalApi:Storage:DatabasePath`). | Replace `SqliteEnterpriseStore` with Postgres/external API connector. |
| `M5-A3` | `Microsoft.Agents.AI.Workflows` (`1.28.0`, MIT) is referenced only in `Hemou.Infrastructure` behind `IWorkflowRunner`. | Preserves Domain purity and decouples Application from preview/fast-moving AF APIs. | Zero AF types in Domain/Application. | Swap `AgentFrameworkWorkflowRunner` behind `IWorkflowRunner`. |
| `M5-A4` | Startup recovery (`WorkflowStartupRecoveryHostedService`) never auto-dispatches: `DispatchPending` → `AwaitingReauthorization`. | Zero bearer/refresh tokens are persisted, so background dispatch is impossible and unsafe. | Requires explicit `Approver` reauthorization; Mock idempotency makes replay safe. | Keep permanent (security invariant). |
| `M5-A5` | Atomic claim uses conditional SQL `UPDATE` on `status` + `row_version` (`TryClaimAsync`); loser gets `409 Conflict`. `EfApprovalRequestRepository.UpdateAsync` maps `DbUpdateConcurrencyException` to `ConcurrencyConflictException` (`409`). | Postgres-native optimistic concurrency without distributed locks or outbox (M6). | Concurrent decision/reject/edit races fail cleanly with `409`. | Revisit if multi-region active-active is introduced. |
| `M5-A6` | SSE fan-out uses in-process `InMemoryApprovalEventBroadcaster` + bounded 256-event `Last-Event-ID` replay buffer. | Meets single-instance real-time push without Redis/SignalR. | Single-instance only; events lost across API restarts. | Replace with Postgres `LISTEN/NOTIFY` or Redis backplane in M11. |
| `M5-A7` | Approver read/decide access requires `Approver`/`Admin` role ∧ tool write scope in caller token ∧ document ACL on all `involved_document_ids`. | Reuses M4 ACLs and scopes without bypassing document security. | Approvers without doc ACL or write scope are denied. | Adjust policy in `DecideApprovalHandler` / `DapperApprovalReadStore`. |
| `M5-A8` | `payload_hash` = SHA-256 hex of canonical sorted-key JSON `{operation, target, finalArgs}` via shared `PayloadHasher` (`Hemou.SharedKernel`). | Deterministic, key-order independent, edit-sensitive. | Conflicting `Idempotency-Key` reuse returns `422`. | Version the hash envelope if canonicalization rules change. |
| `M5-A9` | Strong ETag `"v{n}"` on Mock GET/write responses; missing `If-Match` on `PATCH` → `428`; create has `targetVersionETag = null`. | RFC 9110 / 6585 optimistic concurrency. | Stale `If-Match` returns `412` → `ReconfirmationRequired`. | Extend to `POST` if parent-resource preconditions are added. |
| `M5-A10` | Defaults: `EnforceSeparationOfDuties=true`, `ApprovalExpiryMinutes=60`, `MinRemainingTokenLifetimeSeconds=60`, `ExpirySweepIntervalSeconds=60`, `MaxStepsPerRun=10`. | Secure by default; validated on startup via `WorkflowsOptions`. | All thresholds configurable via `Hemou:Workflows:*`. | Override per environment in `appsettings.*.json`. |
| `M5-A11` | US-5 Playwright e2e (`web/e2e/us5-change-request.spec.ts`) uses `setupMockOidc` + deterministic API/SSE route stubs matching M3/M4 e2e. | Small local LLM tool-calling is non-deterministic in headless browser CI. | Deterministic two-context Engineer + Approver e2e. | Add live Compose smoke test in staging. |
| `M5-A12` | Single DbUp migration `0009_workflows_and_approvals.sql` creates `workflow` schema (`workflow_runs`, `workflow_steps`, `approval_requests`). | Keeps M5 schema atomic and within spec budget. | Additive migration. | Add `0010+` for future schema changes. |
| `M5-A13` | `docs/db/erd.md` is owned by the persistent Neon ERD session and not edited in M5. | Prevents merge conflicts with automated ERD sync. | ERD updated post-audit. | Synced by Neon ERD session. |
| `M5-A14` | ACL filtering on `ListApprovalsQuery` / `GetApprovalDetailQuery` / `GetWorkflowRunQuery` is enforced via `IDocumentAclChecker` post-filter (no cross-context SQL joins); unauthorized detail returns `404`. | Preserves `BoundedContextIsolationTests` (`Workflow` never depends on `Knowledge` or `Retrieval`). | Over-fetch/pagination trade-off on large approval lists. | Introduce a `workflow`-owned ACL projection in M6+ if list pagination scales. |
| `M5-A15` | **Resolved:** `AgentFrameworkWorkflowRunner` uses a 2-executor + `RequestPort` graph (`DraftStepExecutor` → `RequestPort("approval")` → `CompleteStepExecutor`), persisting the AF `ICheckpointStore<JsonElement>` state in `serialized_agent_state` (with raw JSON strings so Postgres `jsonb` preserves `$type` metadata) and restoring via `InProcessExecution.ResumeStreamingAsync` + `SendResponseAsync`. | `RunStreamingAsync` pausing at `RequestInfoEvent` + `SuperStepCompletedEvent` produces a genuine resumable AF checkpoint across fresh DI hosts. | True AF pause/resume verified with Postgres Testcontainers. | Graph can be extended with additional executors/ports as needed. |
| `M5-A16` | All decision (`Approve`, `EditAndApprove`, `Confirm`, `Reject`) and `Reauthorize` requests bind to `ExpectedRowVersion` and `ExpectedPayloadHash`; mismatches return `409 workflow.stale_confirmation` with the refreshed `ApprovalDetailDto`. | Prevents stale client confirmations from executing another approver's unseen edits. | UI re-renders refreshed diff and requires explicit re-confirmation. | Keep permanent (security invariant). |
| `M5-A17` | `dispatch_attempted_at` distinguishes never-dispatched `AwaitingReauthorization` (subject to `ExpiresAtUtc` and expiry sweep) from already-dispatched requests (eligible for post-expiry idempotent outcome reconciliation). | Prevents initiating a first write after the approval deadline while preserving safe recovery after lost HTTP responses. | Requires migration `0009` `dispatch_attempted_at` column. | Keep permanent (security invariant). |
| `M5-A18` | `StartWorkflowHandler`, `DecideApprovalHandler`, and `ReauthorizeApprovalHandler` explicitly publish `DomainEventNotification`s and redacted `ApprovalDecisionAudited` notifications via `IPublisher` after persistence (no DB txn held across HTTP). | Workflow commands are not `ITransactionalCommand`, so `UnitOfWorkBehavior` does not auto-dispatch domain events. | Structured audit logs emitted without long DB transactions; durable outbox arrives in M6. | Migrate to M6 transactional outbox + hash chain. |
| `M5-A19` | `GET /api/approvals/stream` links a `CancellationTokenSource` to the bearer JWT `exp` and re-checks remaining lifetime before every live/replayed write; Angular `ApprovalRealtimeService` reconnects with a refreshed token. | Prevents open SSE connections from outliving JWT expiration. | Short-lived tokens terminate cleanly at `exp`. | Keep permanent (security invariant). |
| `M5-A20` | Frontend OIDC environments (`environment.ts`, `environment.development.ts`) request optional write scopes (`workorders:write`, `changerequests:write`), while Keycloak `scopeMappings` restrict them to `Approver`/`Admin`; `web/package.json` overrides `cross-spawn` to `^7.1.0` (`7.1.2`, MIT). | Enables real Keycloak Approver logins for US-5 and resolves inherited `cross-spawn` GHSA-ghv9-86vm-4v8m without downgrading Angular. | Zero Angular downgrade; 51/51 Vitest + 4/4 Playwright green. | Remove override when `@angular/cli` transitive updates. |

### Deviations Recorded During M5

- `Microsoft.Data.Sqlite` pinned to `10.0.15` (instead of `10.0.0`) to resolve NuGet audit `NU1903` (`GHSA-2m69-gcr7-jv3q`).
- Added `GET /work-orders/{id}` in `Hemou.MockInternalApi` for single-record ETag lookup in `UpdateWorkOrderTool`.
- `KeycloakRealmJsonTests` extended to resolve `optionalClientScopes` for `workorders:write` and `changerequests:write`.
- Added `CallerIdentityDto` in `Hemou.Application.Identity.Contracts`, moved `IWorkflowToolCatalog` and `IDocumentAclChecker` into `Hemou.Application.Workflow.Contracts`, and placed `KnowledgeDocumentAclChecker` in `Hemou.Infrastructure.Knowledge.Queries` to satisfy `BoundedContextIsolationTests`.
- Used EF Core `ComplexProperty` for `ActionDiff` in `ApprovalRequestEntityConfiguration` to satisfy `PersistenceSchemaConventionTests`.
- `InMemoryToolRegistry.ListEnabledTools()` excludes the M4 placeholder `create_work_order` so `ZeroLeakAndToolSecurityTests` preserves `workflow.write_tool_forbidden`.

### ApprovalRequest State Machine

```mermaid
stateDiagram-v2
    [*] --> Pending : StartWorkflowCommand
    Pending --> ReconfirmationRequired : EditAndApprove / Target ETag Drift
    ReconfirmationRequired --> ReconfirmationRequired : EditAndApprove / Drift
    Pending --> DispatchPending : Approve (atomic claim)
    ReconfirmationRequired --> DispatchPending : Confirm (atomic claim)
    DispatchPending --> AwaitingReauthorization : 401 / Timeout / Crash / Startup Recovery
    AwaitingReauthorization --> DispatchPending : ReauthorizeApprovalCommand
    DispatchPending --> ReconfirmationRequired : 412 Precondition Failed
    DispatchPending --> Executed : Mock API 2xx
    DispatchPending --> Failed : Deterministic 4xx
    Pending --> Rejected : Reject
    ReconfirmationRequired --> Rejected : Reject
    Pending --> Expired : Expiry Sweep
    ReconfirmationRequired --> Expired : Expiry Sweep
```

### Crash Recovery Sequence

```mermaid
sequenceDiagram
    actor Approver
    participant API as Hemou.Api (Decide / Reauthorize)
    participant DB as Postgres (workflow.approval_requests)
    participant MOCK as Hemou.MockInternalApi (SQLite)

    Approver->>API: POST /api/approvals/{id}/decision (Approve)
    API->>DB: TryClaimAsync (Pending -> DispatchPending, row_version + 1)
    API->>MOCK: POST /change-requests (Idempotency-Key + Bearer)
    MOCK->>MOCK: Single SQLite Txn (CR-503 + idempotency_records)
    Note over API,MOCK: API crashes before MarkExecuted (DB stays DispatchPending)
    API->>DB: Startup Recovery (DispatchPending -> AwaitingReauthorization)
    Approver->>API: POST /api/approvals/{id}/reauthorize (fresh JWT)
    API->>DB: TryClaimAsync (AwaitingReauthorization -> DispatchPending)
    API->>MOCK: POST /change-requests (SAME Idempotency-Key)
    MOCK-->>API: 201 Created (Idempotent replay of CR-503)
    API->>DB: MarkExecuted (Executed, executor_principal)
```

### Known Gaps

1. **Single-instance SSE replay buffer (`M5-A6`):** Multi-instance API deployments require Postgres `LISTEN/NOTIFY` or a distributed backplane (planned for M11).
2. **ACL post-filter pagination (`M5-A14`):** `ListApprovalsQuery` post-filters by `IDocumentAclChecker` in the application layer; large approval tables will benefit from a `workflow`-owned ACL projection later.
3. **Outbox & tamper-evident hash chain:** M5 raises `WriteToolExecuted` / `ApprovalGranted` / `ApprovalRejected` domain events; M6 adds the transactional outbox and hash-chained audit log.
4. **No background auto-dispatch after restart (`M5-A4`):** Because zero tokens are stored, `AwaitingReauthorization` requires an `Approver` to click **Reauthorize & Retry**.
5. **Single-node SQLite Mock store (`M5-A2`):** `Hemou.MockInternalApi` is a single-node test/demo double, not a clustered enterprise backend.

### Known Gaps & Follow-Ups (M2)

1. **No OCR for scanned PDFs (`FR-ING-4`):** M2 assumes digital selectable-text PDFs; scanned PDFs route to `NeedsOcr` (OCR planned for M7).
2. **Benchmark sample sizes:** Synthetic `MetadataAccuracyBenchmark` runs against 8 drawings across 2 templates (`100%` per-field accuracy), 1 specification (`n=1`), and 2 certificates (`n=2`); broader template variety will be added in M6 (`FR-EVAL-2`).
3. **Pre-M4 authorization:** Review queue and admin chunk endpoints are dev-gated (`EnableAdminEndpoints`) and enforce document-level ACLs using `DevelopmentPrincipals` until Keycloak/OIDC authentication lands in M4.
4. **Deferred M6 compliance features:** Hash-chained tamper-evident audit logging (`NFR-SEC-4`) and automated PII redaction (`NFR-PRIV-1`, using M2's `IsPersonalData` flags) are deferred to M6.
5. **Playwright smoke test:** The US-4 Playwright smoke test (`web/e2e/us4-pump-skid.spec.ts`) executes against a mocked API (`page.route`) in headless Chromium; live Compose full-stack browser e2e is unverified/deferred.

---

## Milestone M3: Assumptions and Decisions

Authoritative spec: [docs/milestones/M3-hybrid-search-cited-answers.md](milestones/M3-hybrid-search-cited-answers.md) Â· ADR: [docs/adr/0007-hybrid-retrieval-and-cited-answers.md](adr/0007-hybrid-retrieval-and-cited-answers.md).
Note: The persistent Neon ERD session will sync `docs/db/erd.md` with migration `0006` after M3.

| ID | Assumption | Context | Rationale | Impact / Reversal |
| :--- | :--- | :--- | :--- | :--- |
| `A-M3-01` | Migration `0006` performs a one-time `INSERT ... SELECT` backfill from `knowledge.documents` into `retrieval.document_metadata`. | Pre-M3 documents already exist in `knowledge.documents`. | Migrations are infrastructure-level; runtime Retrieval still has zero `knowledge.*` joins. | Safe to re-run (`ON CONFLICT DO NOTHING`); reversible by truncating `retrieval.document_metadata`. |
| `A-M3-02` | `ix_retrieval_chunks_docs_hnsw` includes `vector_dims(embedding) = 1024` in its partial predicate. | `retrieval.chunks.embedding` is untyped `vector`; some M1 tests insert 4-dim vectors into `docs`. | Prevents HNSW expression-cast failures on non-1024-dim test rows while matching 1024-dim queries in `PostgresHybridSearchReadStore`. | Reversible in a future migration if `embedding` becomes profile-typed. |
| `A-M3-03` | `OnnxCrossEncoderRerankerTests` use a fake `ICrossEncoderScorer` and temp-file SHA-256 fixtures; `Reranker:Enabled` defaults to `false`. | CI/unit tests should not download HuggingFace weights. | Keeps test runs fast, deterministic, and offline-capable; production mounts read-only weights via `scripts/download-reranker-model.ps1`. | Enable in Compose/prod via `Hemou__Retrieval__Reranker__Enabled=true`. |
| `A-M3-04` | `AcM3_2` tests both (a) 100k chunks at 0.5% ACL selectivity (where Postgres's cost planner naturally picks the `allowed_principals` GIN bitmap scan, verified with 10/10 exact recall and 0 leaks, plus local `EXPLAIN` verifying `ix_retrieval_chunks_docs_hnsw` eligibility) and (b) 20k chunks at ~12.5% ACL selectivity where Postgres picks `ix_retrieval_chunks_docs_hnsw` naturally without planner flags (`>= 9/10` recall and `UsedExactFallback=true` under tiny `HnswMaxScanTuples`). | Postgres cost-based planner switches from HNSW to GIN bitmap scan at `<1%` selectivity. | Verifies both extreme-selectivity exactness and natural HNSW iterative-scan + fallback behavior. | Test-only fixture shaping. |
| `A-M3-05` | `IRetrievalProjectionWriter` is extended for Decision X1 metadata sync (`UpsertDocumentMetadataAsync`, `DeleteDocumentMetadataAsync`). | Lead decision L1: public contract change justified by Decision X1. | Ensures `retrieval.document_metadata` commits atomically with `knowledge.documents` in the same UoW. | Interface extension; all Knowledge mutation paths wired. |
| `A-M3-06` | `conversation` schema tables live in migration `0006` alongside `retrieval.document_metadata`. | Lead decision L2. | Single cohesive M3 migration for DbUp. | Additive schema; reversible via new migration. |
| `A-M3-07` | `CpuBenchmark_RrfAndReranker_StaysWithinResourceBudget` uses a fake `ICrossEncoderScorer` (native ONNX CPU/RSS calibration was not measured against real model weights); tagged `[Trait("Category", "Benchmark")]` and runs in default `dotnet test` unless filtered. | Real ONNX model weights are not downloaded in CI. | Provides deterministic regression coverage of RRF + reranker orchestration; native CPU/RSS calibration must be measured with real weights in staging. | Run with `--filter "Category!=Benchmark"` to exclude, or measure natively with `scripts/download-reranker-model.ps1`. |
| `A-M3-08` | `Message.Citations` are persisted via `IConversationRepository.SaveCitationsAsync` in the shared UoW transaction. | `PersistenceSchemaConventionTests` requires every EF entity type to have `IEntityTypeConfiguration<T>`. | Keeps `Citation` as a pure Domain VO without EF shadow-key workarounds. | Reversible if `Citation` is later mapped as a separate EF entity. |
| `A-M3-09` | `MetadataQueryAllowList` excludes personal-data fields from structured query predicates; automated PII redaction across document text arrives in M6. | `FR-RET-6` structured queries. | Restricts structured query predicates to non-PII engineering metadata; full PII redaction (`NFR-PRIV-1`) is scoped to M6. | Reversible by adding fields to `MetadataQueryAllowList`. |
| `A-M3-10` | M3 Playwright smoke tests (`web/e2e/m3-cited-chat.spec.ts`) run against stubbed API routes (`page.route`). | Live Ollama/Postgres stack is not started during `web/` unit/e2e CI. | Verifies US-1/US-2/US-3 UI flows, citations, and preview drawer deterministically. | Full-stack live Compose e2e deferred. |

```mermaid
flowchart LR
    Q[Query + Principals] --> RTR[IQueryRouter: docs]
    RTR --> ACL[SQL ACL Pre-Filter]
    ACL --> HNSW[HNSW Iterative Scan / Exact Fallback]
    ACL --> FTS[Postgres FTS GIN]
    HNSW --> RRF[RRF Fusion: 1-based, k=60]
    FTS --> RRF
    RRF --> RNK[ONNX Rerank: timeout -> RRF]
    RNK --> ABS{AbstentionPolicy}
    ABS -->|Pass| BUD[Token Budget 4096]
    BUD --> PRM[Nonce Untrusted Delimiters]
    PRM --> SSE[SSE delta + citation + done]
    X1[Knowledge Mutations] -->|Same UoW X1| META[retrieval.document_metadata]
    REV[ACL Revoked] -->|IChunkAclVerifier| HIST[History Read / Prompt Assembly Redacted]
```

### Known Gaps & Follow-Ups (M3)

1. **ONNX model volume provisioning:** `scripts/download-reranker-model.ps1` provisions quantized `cross-encoder/ms-marco-MiniLM-L6-v2`; operators must mount it read-only and set `Expected*Sha256` before enabling `Reranker:Enabled`.
2. **Pre-M4 caller identity:** Chat, conversation, and preview endpoints still resolve caller principals from `Hemou:Ingestion:DevelopmentPrincipals` until OIDC/JWT arrives in M4.
3. **Structured question detection:** `StructuredQuestionDetector` uses deterministic intent rules for certificate-expiry queries; broader multi-index routing arrives in M9.
4. **Live Compose e2e:** US-1/US-2/US-3 Playwright tests use stubbed routes (`A-M3-10`).

---

## Milestone M4: Assumptions and Decisions

Authoritative spec: [docs/milestones/M4-identity-authorized-tools.md](milestones/M4-identity-authorized-tools.md) Â· ADR: [docs/adr/0008-oidc-jwt-passthrough-and-rbac.md](adr/0008-oidc-jwt-passthrough-and-rbac.md).
Note: The persistent Neon ERD session will sync `docs/db/erd.md` with migrations `0007` and `0008` after the M4 audit (`docs/db/erd.md` is not created in M4).

| ID | Assumption | Context | Rationale | Impact / Reversal |
| :--- | :--- | :--- | :--- | :--- |
| `LA-1` | Real API routes win over spec matrix paths (review stays `/api/review/items`; reprocess stays bulk `POST /api/knowledge/documents/reprocess`). **Coordinator-approved.** | Spec table used illustrative paths differing from M1/M2 endpoints. | Avoids breaking existing API contracts and frontend services. | Documented in `docs/security.md`. |
| `LA-2` | `GET /api/knowledge/documents/{id}/revisions` is deferred; revision history is returned in `GET /api/knowledge/documents/{id}`. **Coordinator-approved.** | Listed in spec matrix, but no M4 commit owns it and it does not exist on M3 base. | Prevents unrequested endpoint scope expansion while preserving full revision history via document detail. | Deferred to future milestone. |
| `LA-3` | `GET /api/ingestion/jobs` requires `RequireAdmin`. | Existing list endpoint omitted from spec matrix. | Matches `POST /api/ingestion/jobs` admin policy. | Reversible via policy attribute. |
| `LA-4` | Non-Development API/Security tests use an in-memory RSA signing key rather than live Keycloak. | Integration/security tests run fast and offline in CI. | Keycloak realm JSON (`hemou-realm.json`) is validated separately by `KeycloakRealmJsonTests` and Compose demo smoke. | Deterministic CI without Keycloak container overhead. |
| `LA-5` | Keycloak roles are realm roles via `realm_access.roles` mapped to `HemouRole`; `groups` map to `group:{name}`; `sub` maps to `user:{sub}`. | Keycloak OIDC token structure. | Keeps `user:{sub}` at `AllPrincipals[0]` so conversation `owner_principal` is strictly bound to OIDC `sub`. | Reversible in `KeycloakJwtClaimsHelper` / `HttpContextCurrentUserAccessor`. |
| `LA-6` | Demo token forwarding defaults to `PassThrough` (`MockInternalApi` explicitly accepts `hemou-api`); `Rfc8693TokenExchangeStrategy` is implemented and unit-tested. | Simplifies local Keycloak demo while preserving RFC 8693 readiness. | Both strategies keep `ValidateAudience = true`; never disables audience checks. | Switch via `Hemou:Tools:TokenForwardingMode=Rfc8693`. |
| `LA-7` | Default Ollama chat model remains `llama3.2:3b`. | `qwen3.5:4b` is optional if RAM budget permits. | Fits the 4.8 GB CPU-only Compose budget. | Configurable via `HEMOU_AI_CHAT_MODEL`. |
| `LA-8` | `GitHubCopilotChatAdapter` is a disabled-by-default seam (`ICopilotSdkChatBridge` + `NotConfiguredCopilotChatBridge`). | No Copilot SDK NuGet package is referenced; `Ollama` remains default. | Zero network calls in tests; ready to wire SDK bridge later with built-in tools disabled. | Switch via `Hemou:Ai:ChatProvider=GitHubCopilot`. |
| `LA-9` | `docs/db/erd.md` is not created in M4. | File is absent on M3 base. | Persistent Neon ERD session owns `docs/db/erd.md` post-audit. | Synced after M4 audit. |
| `LA-10` | `Admin` does not bypass document ACLs on content reads (`404 Not Found` until explicit override). | Spec rule for least privilege. | Prevents silent admin access to restricted content; explicit overrides are audited. | Enforced by SQL ACL pre-filters. |
| `LA-11` | Uploaded document initial ACL = `UploadDefaultPrincipals` union uploader `user:{sub}` (or `role:DocumentController` + `user:{sub}` when empty). | `POST /api/ingestion/uploads` needs non-empty `allowed_principals`. | Ensures uploader can track and read their upload without leaking to unrelated users. | Configurable via `Hemou:Ingestion:UploadDefaultPrincipals`. |
| `LA-12` | Keycloak pinned to `26.1.4` (Apache-2.0) with explicit built-in scopes (`basic`, `roles`, `profile`, `email`) in `hemou-realm.json`. | Custom `clientScopes` in Keycloak 26 suppresses default scopes (`sub` / `realm_access.roles`). | Verified by `KeycloakRealmJsonTests`. | Update `HEMOU_KEYCLOAK_IMAGE_TAG` to upgrade. |
| `LA-13` | Migrations `0007_upload_jobs_and_creator.sql` (`created_by`, `target_document_id`, partial unique index excluding `SingleDocument`) and `0008_document_acl_overrides.sql` (`acl_overridden`, `acl_overridden_by`, `acl_overridden_at`). | Upload job ownership, concurrent uploads, and persistent ACL overrides across FullSync/Reprocess. | Preserves `AclOverrideRule` across re-ingestion and allows `upload` docs to reprocess via `SingleDocument`. | Additive schema migrations. |
| `LA-14` | `SlidingWindowUserToolRateLimiter` is in-memory per instance, keyed by `sub`. | Single-instance M4 deployment. | Prevents per-user tool abuse before HTTP calls; distributed limiter deferred to M11. | Replace `IUserToolRateLimiter` with Redis in M11. |
| `LA-15` | Per-call random nonce `<untrusted_source nonce="...">` delimiters wrap both retrieved chunks and tool outputs, escaping `<` and nonce strings. | Prompt-injection mitigation (`FR-TOOL-3`). | Prevents injected tool data from closing delimiter tags. | Enforced in `RagPromptBuilder` and `StreamChatReplyHandler`. |
| `LA-16` | LLM proposes tool calls via `FunctionCallContent`; malformed/invalid args are rejected by pure BCL `System.Text.Json` `JsonSchemaToolArgumentValidator` (no external schema dependency) and emit a `failed` `tool_call` SSE event without crashing the stream. | Deterministic, safe tool execution. | Never throws 500 on malformed tool arguments. | Enforced in `InvokeReadToolHandler` and `StreamChatReplyHandler`. |
| `B-1` | `ICopilotSdkChatBridge` + `NotConfiguredCopilotChatBridge` shipped as the `GitHubCopilot` chat-only seam. | Same as `LA-8` (no Copilot SDK package installed). | Keeps `Hemou.Infrastructure` free of unverified dependencies. | Implement `ICopilotSdkChatBridge` when SDK is added. |
| `B-2` | `ICurrentUserAccessor` and `IUserTokenAccessor` live in `Hemou.Application.Identity.Contracts` with `GetCurrentUserSubject()`. | `Workflow` needs user `sub` and bearer token without violating `BoundedContextIsolationTests`. | Keeps `Workflow` isolated from `Identity` Domain/Infrastructure. | Enforced by architecture tests. |
| `C-1` | Angular OIDC uses `angular-auth-oidc-client` `22.0.3` (MIT) with PKCE `S256`; `AuthService` extracts `realm_access.roles` from JWT/userData and `ChatStreamService` attaches `Authorization: Bearer` via `fetch()`. | Native `EventSource` cannot send headers; query-string tokens are forbidden. | Supports 401 single-refresh + reconnect and re-login prompt. | Verified by Vitest and Playwright. |
| `C-2` | `m4-auth-upload-sse.spec.ts` Playwright test uses mocked RS256 OIDC endpoints and API route interception; live Compose e2e is provided via `scripts/demo.ps1` / `scripts/demo.sh`. | Keeps `web/` CI fast and offline without Docker Keycloak. | Verifies PKCE callback, upload smoke, tool badge, and SSE `Authorization: Bearer` header in Chromium. | Run `scripts/demo.ps1` for live Keycloak + Ollama + MockInternalApi verification. |

#### 1. Token Flow (`UI â†’ API â†’ Workflow â†’ MockInternalApi`)

```mermaid
sequenceDiagram
    actor User
    participant UI as Angular SPA (PKCE S256)
    participant KC as Keycloak (hemou realm)
    participant API as Hemou.Api (JWT + RBAC)
    participant WF as Workflow (InvokeReadTool)
    participant MOCK as Hemou.MockInternalApi

    User->>UI: Sign in
    UI->>KC: Authorization Code + PKCE
    KC-->>UI: Access Token (sub, realm_access.roles, groups, scope, aud=hemou-api)
    User->>UI: Send chat message
    UI->>API: POST /api/chat/stream (Authorization: Bearer JWT)
    API->>API: Validate JWT (iss, aud, sig, exp) & map Principals
    API->>WF: Mediator InvokeReadToolCommand
    WF->>WF: Check registry, Read-only, System.Text.Json BCL validator, rate limit, timeout
    alt TokenForwardingMode = PassThrough (default)
        WF->>MOCK: GET /assets/P-101 (Bearer user JWT)
    else TokenForwardingMode = Rfc8693
        WF->>KC: POST /token (grant_type=token-exchange, subject_token, aud=hemou-internal-api)
        KC-->>WF: Exchanged user JWT
        WF->>MOCK: GET /assets/P-101 (Bearer exchanged JWT)
    end
    MOCK->>MOCK: Validate JWT (ValidAudiences + scope claim)
    MOCK-->>WF: 200 JSON (or 401/403 mapped to workflow.upstream_*)
    WF-->>API: ToolInvocationResult (IsUntrusted=true) + SSE tool_call
    API-->>UI: Untrusted-delimited LLM answer + citations + done
```

#### 2. Authorization Decision Flow (`401 â†’ 403 â†’ 404`)

```mermaid
flowchart TD
    REQ[Incoming HTTP Request] --> HEALTH{Route is /api/health*?}
    HEALTH -->|Yes| ALLOW[AllowAnonymous -> 200 / 503]
    HEALTH -->|No| JWT{Valid Bearer JWT?<br/>iss, aud, sig, exp}
    JWT -->|No| R401[401 Unauthorized]
    JWT -->|Yes| ROLE{Caller roles satisfy<br/>endpoint policy union?}
    ROLE -->|No| R403[403 Forbidden]
    ROLE -->|Yes| ACL{Document ACL / Conversation sub<br/>/ Job creator check passes?}
    ACL -->|No - Document/Conv| R404[404 Not Found<br/>prevents existence leak]
    ACL -->|No - Job GET| R403J[403 Forbidden]
    ACL -->|Yes| R200[200 / 202 / 204 / SSE]
```

### M4 Audit Remediation
- **Item 1 (Pure-BCL Schema Validator):** Removed `JsonSchema.Net` (whose transitives carried `OSMFEULA` commercial terms) and replaced it with a zero-dependency `System.Text.Json` `JsonSchemaToolArgumentValidator` + `ToolSchemaStartupValidator` failing closed on unknown keywords at startup.
- **Item 2 (Role-Gated Keycloak Scopes):** Set `fullScopeAllowed: false` on `hemou-web` and gated `workorders:read` and `changerequests:read` via realm `scopeMappings` to `Engineer`, `Approver`, and `Admin` (`assets:read` remains available to `Reader`+).
- **Item 4 (`GET /api/knowledge/documents/{id}/chunks`):** Tightened to `RequireAdmin` + Document ACL check (`403` non-Admin, `404` Admin without ACL, `200` Admin with ACL).
- **Item 8 (Post-Tool Prompt Re-Budgeting):** Added `Hemou:Chat:MaxToolResultTokens` (`1024` default) and post-tool re-budgeting in `StreamChatReplyHandler` (truncating tool payloads inside nonce delimiters first, then dropping oldest history, while preserving system/security framing).


## M9 assumptions

| ID | Area | Assumption | Context / Rationale | Alternatives Considered | Impact |
| --- | --- | --- | --- | --- | --- |
| M9-A1 | Licensing / Contract parsers | Contract parser packages are pinned to exact versions in `Hemou.Infrastructure.csproj`; the full transitive closure added by them was verified from `project.assets.json` and each package `.nuspec`/`LICENSE.txt`: `Microsoft.OpenApi` `2.13.1` (MIT), `Microsoft.OpenApi.YamlReader` `2.13.1` (MIT), `SharpYaml` `2.1.5` (MIT, transitive), `ByteBard.AsyncAPI.NET.Readers` `4.0.0` (Apache-2.0), `ByteBard.AsyncAPI.NET` `4.0.0` (Apache-2.0, transitive), `YamlDotNet` `13.0.1` (MIT, transitive), `protobuf-net.Reflection` `3.4.51` (Apache-2.0), `protobuf-net.Core` `3.4.51` (Apache-2.0, transitive). | M9 spec requires pinned, permissively licensed parsers; zero AGPL/GPL/MPL/commercial packages were introduced. `Microsoft.OpenApi` stays on the latest `2.x` line (the `3.x` line is out of the mandated v2 support matrix); legacy `Microsoft.OpenApi.Readers` `1.x` is not used. `ByteBard.AsyncAPI.NET` `4.0.0` reads AsyncAPI `2.x` and `3.x` (2.x documents are upgraded to the v3 model). | `Microsoft.OpenApi.Readers` 1.x; `Microsoft.OpenApi` 3.x; `Google.Protobuf` (runtime, not a `.proto` source parser) | License inventory remains MIT/Apache-2.0 only. |
| M9-A2 | Detection / Contracts | Contract files are detected inside `SoftwareKnowledge` (`ApiContractFileDetector`: `.proto`, or `.yaml`/`.yml`/`.json` whose root declares an `openapi` or `asyncapi` key; versions outside OpenAPI 3.0/3.1 and AsyncAPI 2.x/3.x are reported as Unsupported by the parsers) instead of registering detectors in the Knowledge `FormatRegistry`. | Contracts come only from synced repositories; registering in `FormatRegistry` would route them through the document ingestion pipeline (`ParseWorker`), which M9 must not touch. | Register OpenAPI/AsyncAPI/Proto detectors in `FormatRegistry` | Uploaded documents that happen to be specs are still indexed as plain docs. |
| M9-A3 | Persistence / Contracts | `software_knowledge.api_contracts` stores `commit_sha` (nullable) and uses `UNIQUE NULLS NOT DISTINCT (repository_id, relative_path)`. | `commit_sha` is needed for `repo/path@commit` citations of contract chunks; `NULLS NOT DISTINCT` keeps the path unique for future non-repository (uploaded) contracts where `repository_id` is NULL. | Derive commit from `code_units`; plain `UNIQUE` | Requires PostgreSQL 15+ (already the baseline). |
| M9-A4 | Security / Ref resolution | The contract snapshot bundle contains only contract-candidate files (`.proto`, `.yaml`, `.yml`, `.json`) of the live code units at their committed snapshot, overlaid with the files changed by the current sync. Symlink entries never reach the bundle because the M8 Git connector skips them; `ContractSnapshotFile.IsSymbolicLink` is still honoured and rejected by `ImmutableSnapshotRefResolver`. | `$ref`/import targets resolve exclusively from this in-memory map; no filesystem or network access happens during parsing. | Read referenced files from the Git workspace | References to non-spec file types (e.g. `.txt`) resolve as not found (Malformed). |
| M9-A5 | Security / Effective auth | Missing security at both operation and root level is persisted as `{"kind":"unknown"}` and is never treated as anonymous; only an explicit `security: []` (Anonymous) or a `{}` alternative (anonymous allowed as an OR alternative) express anonymous access. Protobuf RPC methods and AsyncAPI `MessageSchema` entries are always Unknown. | Avoids over-reporting endpoints as public. Protobuf has no standard auth declaration. | Default missing security to anonymous | Router/answer layer must render Unknown as "not declared in the contract". |
| M9-A6 | AsyncAPI / Auth & direction | AsyncAPI 2.x `subscribe` is mapped to direction `send` and `publish` to `receive` (application perspective, aligned with 3.x `action`). Server-level security applies to operations only when every declared server has security (OR-union of the server requirements); otherwise operations without explicit security are Unknown. 3.x security entries are scheme references, each forming its own OR alternative with the scheme's scopes. | AsyncAPI 2.x has no operation-level security; mixed secured/unsecured servers cannot be attributed safely. | Map 2.x verbs literally; use the first server's security | Conservative Unknown for mixed-server documents. |
| M9-A7 | Limits / Contract parsing | `Hemou:CodeKnowledge:Contracts` caps (`MaxSchemaDepth` 32, `MaxSpecFileBytes` 1 MiB, `MaxReferencedFiles` 64, `MaxTotalReferencedBytes` 8 MiB, `MaxExpandedNodes` 200000, `ParseTimeoutSeconds` 10) are enforced per parse. `MaxExpandedNodes` counts nodes produced by expansion (YAML alias expansion, inlined external refs and rendered schemas), not raw document size (bounded by `MaxSpecFileBytes`). External ref chains deeper than `MaxSchemaDepth` fail the parse (LimitExceeded); rendered operation schemas beyond the depth are truncated with an `x-hemou-truncated-ref` marker and circular refs are emitted as `x-hemou-circular-ref`. | Bounds CPU/memory against ref/alias bombs without rejecting legitimately deep but finite schemas in chunk rendering. | Fail on any deep schema | Over-limit or malformed specs leave the previous valid contract untouched. |
| M9-A8 | Integration events | `ApiContractIndexedV1` carries `RelativePath` and `CommitSha` once at contract level; `ApiOperationPayloadV1` items do not repeat them. | Every operation of an event shares the same file and commit; avoids payload duplication. | Repeat path/commit per operation | Retrieval consumer combines contract-level path/commit with each operation when building chunks. |
| M9-A9 | Build / Package aliasing | `protobuf-net.Reflection` is referenced with `Aliases="ProtobufNetReflection"` and consumed via `extern alias`. | `Google.Protobuf` (transitive via `Microsoft.ML.Tokenizers`) defines the same `Google.Protobuf.Reflection` type names, causing ambiguous references. | Remove the transitive dependency | Only the two protobuf contract files use the alias. |
| M9-A10 | Retrieval / `api_specs` profile | Migration `0017` adds `retrieval.chunks.api_locator` and a partial HNSW index for `index_profile = 'api_specs'` sized like the `code` profile (768 dimensions); the `api_specs` `IndexProfile` configuration and the retrieval consumer for the contract events are delivered with the C3 retrieval work. | Keeps this change to schema + contract indexing; the existing FTS index is not per-profile, so no extra FTS index is needed. | Add the profile config now | Delivered in C3: `api_specs` profile (`nomic-embed-text`, 768, `simple`, `300/512/0`) and `ApiContractsOutboxConsumer` (`retrieval-api-contracts`). |
| M9-A11 | Retrieval / ACL guard | Unreleased migration `0017` also creates `retrieval.api_contract_acls (api_contract_id, acl_version, allowed_principals)` holding the newest applied `AclVersion` per contract. Indexed and AclChanged events apply principals only when the event version is strictly greater than the stored one (equal/older ignored, same strict `<` semantics as M8); a stale Indexed event still rebuilds chunk content but stamps the newest stored principals. Removed deletes chunks and the guard row. | Retrieval must not read `software_knowledge.*`, so the monotonic guard needs its own retrieval-owned state; `retrieval.chunks` cannot store a version without a schema change per row. | Store `acl_version` on every chunk | One small guard table; no new migration file. |
| M9-A12 | Retrieval / ACL revocation | An `ApiContractAclChangedV1` with an empty principal set deletes the contract's `api_specs` chunks instead of updating them; non-empty sets only `UPDATE allowed_principals` (no re-embedding). | `retrieval.chunks.allowed_principals` must be non-empty. | Keep chunks with a sentinel principal | Re-granting access requires the next Indexed event to restore chunks. |
| M9-A13 | Retrieval / `api_specs` chunking | One chunk per operation/channel/RPC/message; text = kind/method/path header, identifier, simple names of dotted identifiers (`Names:` line, so `simple` FTS matches `ChargeRequest` inside `shop.billing.ChargeRequest`), contract, summary, effective auth JSON, request/response schema JSON, truncated deterministically to `MaxTokens * 3.5` characters. Overlap is `0`. | The `simple` parser keeps `/api/v1/orders/{id}` and `order.created` intact but treats dotted proto names as one lexeme. | Use a custom text search configuration | Very large schemas are truncated in the chunk (full schema stays in the catalog). |
| M9-A14 | API / Contract catalog | `GET /api/contracts` and `GET /api/contracts/{id}` (Reader policy) filter by principal overlap in SQL on both contracts and operations; unauthorized or unknown ids return `404`. Responses do not expose `allowedPrincipals`. Catalog ACL changes rely on the A1 sync updating `api_contracts`/`api_operations.allowed_principals`. | Matches the M8 `/api/code` 404-not-403 convention. | Return 403 | Hybrid search hits for `api_specs` chunks have an empty title until router/citation work (C4). |
| M9-A15 | Retrieval / Routing plan | `QueryRoutingPlan` is `(TargetProfiles, TypedFilters, Reason, UseStructuredQuery)` plus an optional 5th field `StructuredPredicates`, which carries M3 structured-metadata predicates (e.g. `expiry_date WithinDays 30`). `RoutingReason` is an enum: `ManualOverride`, `StructuredMetadata`, `ApiIntent`, `EventIntent`, `RpcIntent`, `CodeIntent`, `DocsIntent`, `MixedIntent`, `LlmClassified`, `Fallback`. `DocsOnlyQueryRouter` is deleted. | Preserves M3 structured routing exactly (docs profile, typed `Certificate` filter, expiry predicate) inside the new plan; the routing fixture suite asserts profile set, typed filters, predicates and reason. | Keep predicates inside the handler | Callers read structured predicates from the plan. |
| M9-A16 | Retrieval / Router rules | `RuleAndLlmQueryRouter` (Infrastructure) is deterministic-first. (1) A manual override wins (normalized, de-duplicated, not intersected with `DefaultProfiles`). (2) M3 structured-metadata questions → `docs` + structured query. (3) Signal rules: HTTP method+path, `endpoint`, `operationId`, `schema`, `payload`, `OpenAPI`/`swagger` → `api_specs` (adds `code` when asking about handler/implementation/class/validation); event/topic/channel/publish/subscribe/AsyncAPI/dotted topics → `api_specs`; proto/gRPC/rpc/message → `api_specs`; class/method/function/file extensions/CamelCase identifiers → `code`; policy/procedure/document/clause/revision → `docs`. (4) Results are intersected with permitted profiles (`DefaultProfiles` ∩ configured index profiles); an empty result → `Fallback` to all permitted profiles. | Predictable, testable, zero added latency. | LLM-first routing | Ambiguous queries search all permitted profiles. |
| M9-A17 | Retrieval / LLM classification | LLM classification is OFF by default (`EnableLlmClassification=false`). When enabled, it runs only when no rule fires, and is bounded by `LlmTimeoutSeconds` through a linked cancellation token. It can only select permitted profiles. Timeouts and failures fall back deterministically and log only the exception type. Caller cancellation is rethrown. | Matches the M9 risk register (LLM routing must not add >2 s per turn on CPU). | Always classify with the LLM | No LLM call on the default path (asserted by tests). |
| M9-A18 | Retrieval / Cross-profile fusion | Each target profile runs its own branch: the query is embedded with that profile's model via `IBatchEmbeddingService.EmbedAsync(profile, …)`, and the existing per-profile hybrid SQL applies ACL principal and profile pre-filters before ranking, followed by intra-profile RRF. Branches run in parallel, bounded by `MaxConcurrentBranches` (`SemaphoreSlim`), and each is capped at `min(CandidateLimit, PerProfileCandidateLimit)` candidates. Branches are fused by RRF on ranks only (`Σ 1/(60+rank)`), with ties broken by branch order then `ChunkId`. Raw similarity scores are never compared across profiles. Every hit carries `IndexProfile` provenance. | Different embedding models produce incomparable similarity scales. | Score normalization across models | Single-profile plans keep the exact pre-M9 flow, with no per-profile cap. |
| M9-A19 | Retrieval / Reranking & degraded branches | The cross-encoder reranker (when enabled) runs within each branch using the existing per-profile settings; it does not rerank across profiles. If a branch fails (e.g. embedding provider or dimension error), it is skipped and the remaining branches are fused; the search fails only when every branch fails. | Rerank logits from a mixed candidate set would reintroduce cross-model score comparison into fusion. A single unavailable profile should not break Auto chat. | Rerank the fused list; fail the whole search | Answers may omit one profile during partial outages (warning logged). |
| M9-A20 | Conversation / Scopes & citations | `ChatRequest.scopes` (`auto`/`docs`/`code`/`api_specs`; unknown values → 400 `scopes`) takes precedence over the legacy `mode`. Null or empty scopes, or any `auto`, means router Auto. When scopes are null, `mode` `code`/`docs` maps to a single-profile override. Without scopes or mode, chat now uses Auto routing instead of docs-only. Citations carry `indexProfile` and, for `api_specs`, an `api` block with title `"{relativePath} › {METHOD path | path | operationId}"`. Provenance is persisted in the existing citation locator JSONB; legacy rows read as `code` when a code locator exists, otherwise `docs`. No migration. | Frozen M9 frontend contract. | New citation columns | Old conversations keep rendering. |
| M9-A21 | Performance / Hardware scope (Coordinator acceptance) | The M9 router benchmark measured a p95 of 386.6 ms for the 3-profile Auto-fallback search over 9k chunks, using **fake** query embeddings (model inference excluded), with a test-process working set of 147 MB. It did **not** measure real-model CPU TTFT or full multi-container RAM. The **Coordinator accepted** the 4.8 GB CPU-only hardware scope for M9: real Ollama TTFT was already measured in M7 at 3.52 s warm CPU p95 (target < 8 s), and full multi-container RAM plus the 500-user load benchmark will be verified in the M11 JMeter run. | Avoid overstating benchmark coverage while not blocking M9 on whole-stack load testing that M11 owns. | Claiming the 4.8 GB / TTFT targets from the router benchmark alone | M11 must report whole-stack RAM and TTFT under load. |
| M9-A22 | Retrieval / API contract deletion tombstone | `ApiContractRemovedV1` carries the contract's current `AclVersion`. The consumer deletes the chunks and upserts a tombstone (`is_deleted = true`, `acl_version = GREATEST(stored, event)`); it never deletes the guard row. `ApiContractIndexedV1` with `AclVersion <= stored` on a tombstone is skipped. Only a strictly newer version clears the tombstone. `AclChanged` on a tombstone only advances the version. Live rows keep the strict `<` guard. A re-added contract file receives a new `ApiContractId` (`ApiContractId.New()` in `SyncRepositoryContractsHandler`), so a per-id tombstone never blocks genuinely new content. `0017` was edited in place (pre-release). | Out-of-order outbox delivery (a retried v1 index after revoke+remove) must not resurrect revoked content. | Deleting the guard row (allowed resurrection) | Tombstone rows remain for removed contracts (one small row each). |
| M9-A23 | Software knowledge / Parser resource bounds | YAML is pre-scanned with SharpYaml parser events (`YamlAliasExpansionGuard`) before loading. Expanded node counts saturate at `MaxExpandedNodes + 1` (no `long` overflow), and recursive or undefined aliases are rejected, so billion-laughs fails as `LimitExceeded`. Protobuf nested-message traversal enforces `MaxSchemaDepth`. OpenAPI, AsyncAPI and protobuf loops check the resolver timeout/cancellation token cooperatively. `api_specs` chunks are capped with the canonical Knowledge token counter (`CharsPerTokenTokenCounter`), using a binary-search prefix trim to `MaxTokens` = 512 instead of a character estimate. The counter is exposed to Retrieval through the new public contract `Hemou.Application.Knowledge.Contracts.ITextTokenCounter`, because bounded-context isolation forbids Retrieval from depending on Knowledge domain or infrastructure types. | AC-M9-1 requires explicit, testable resource limits, and chunk budgets must use the same counter as the rest of retrieval. | Relying on the await-level timeout only; chars x 3.5 cap (allowed 538 tokens) | Oversized operations are truncated deterministically. |

## M10 assumptions

| ID | Area | Assumption | Context / Rationale | Alternatives Considered | Impact |
| --- | --- | --- | --- | --- | --- |
| M10-A1 | Persistence / Graph engine | The service graph is stored in plain PostgreSQL tables (`software_knowledge.service_nodes`, `node_assertions`, `graph_edges`, `graph_slices`; migrations `0018`/`0019`) and traversed with a Dapper `WITH RECURSIVE` query in `PostgresServiceGraphReadService`. No extension is installed. | Apache AGE is missing on several managed PostgreSQL offerings, and the per-hop ACL predicates are ordinary relational joins (ADR 0014). | Apache AGE (openCypher); Neo4j | Single standard Postgres image; traversal performance relies on the edge indexes and caps. |
| M10-A2 | Domain / Aggregate naming (spec deviation) | The spec's `ServiceNode` aggregate root, `IServiceNodeRepository`, `EfServiceNodeRepository` and `ProvenanceKind` are implemented as the `RepositoryGraphSlice` write aggregate (one repository at one commit), canonical `service_nodes` identity rows, `IServiceGraphRepository` / `DapperServiceGraphRepository`, and `GraphProvenance`. The spec's `SearchGraphNodesQuery` / `GetBlastRadiusQuery` are `IServiceGraphReadService.SearchNodesAsync` / `GetImpactAsync`. | The repository is the real ownership and consistency boundary (per-repo replace, ACL version, tombstone). A shared node root would make every sync contend on popular nodes, and set-based delete/insert is simpler in Dapper. | EF repository with a `ServiceNode` root | Names differ from the spec; behaviour matches the acceptance criteria. |
| M10-A3 | Domain / Canonical identity | Nodes merge only on an identical canonical key (`service:{org}/{app}`, `endpoint:http:{org}/{app}:{METHOD} {route}`, `endpoint:grpc:{pkg.Svc}/{Method}`, `channel:{protocol}:{scope}/{address}`, `event:{protocol}:{scope}/{address}#{Msg}`, `schema:{ns}/{Name}@{version}`, `datastore:{engine}/{name}`, `unresolved:{kind}:{raw}`) or a configured `ServiceAliases` entry. Route parameters, numeric and GUID segments normalize to `{}`. Meaningful case is preserved; keys are capped at 512 characters. | Fuzzy name matching would merge unrelated services and could link across ACL boundaries. | Similarity-based merging | Services named differently across repositories need an explicit alias. |
| M10-A4 | Domain / Provenance & confidence | Every assertion and edge carries `declared` (contract/manifest), `inferred` (client code, compose links) or `unresolved` provenance and a confidence in `[0, 1]`. Within a slice, one assertion per canonical key is kept (`declared` > `inferred` > `unresolved`, then confidence), one edge per `(from, to, kind, protocol)` (confidence, then provenance), and self-loops are dropped. | Lets the UI and answers distinguish contract facts from heuristics. | Boolean "verified" flag | Inferred-only nodes are shown with lower-confidence badges. |
| M10-A5 | Concurrency / Slice rebuild | `RebuildRepositoryGraphSliceCommand` runs after every repository sync, including ACL-only syncs, and rebuilds the whole slice. `DapperServiceGraphRepository` writes under `pg_advisory_xact_lock(hashtextextended('graph-slice:' \|\| repoId, 0))`, replaces only that repository's assertions and edges, and skips writes whose `acl_version` is older than the stored slice (`SkippedStale`). Removal leaves a tombstone; only a strictly newer `acl_version` resurrects it. | Matches the M8/M9 monotonic ACL-version and tombstone semantics; full rebuilds avoid incremental diff bugs. | Incremental edge diffs | Rebuild cost is linear in repository size. |
| M10-A6 | Persistence / Orphan nodes | Canonical `service_nodes` rows whose last assertion was removed are not garbage-collected. They are invisible to every caller (no authorized assertion) and are reused if the key reappears. | Avoids cross-repository delete races on shared identities. | Delete nodes when the last assertion goes | Orphan rows accumulate until a future cleanup job. |
| M10-A7 | Security / Per-hop ACL | Every recursive step requires the edge's `allowed_principals` to overlap the caller's principals, the owning repository's live ACL to admit the caller, and an authorized assertion on the target node. The start node must also be visible. Invisible nodes and edges return `404`; an unauthorized intermediate stops the walk, so nothing beyond it is reachable or counted. | Zero-leak requirement (AC-M10-3): no existence leak through paths, counts or truncation flags. | Filtering the final result set only | Users with partial access see a smaller graph, not a redacted one. |
| M10-A8 | Limits / Traversal bounds | `MaxTraversalDepth` 4 (validator ≤ 8), `MaxExpandedNodes` 200, `MaxExpandedEdges` 500 and `QueryTimeoutSeconds` 2 are enforced by the read service. Requested depth is clamped (not rejected); `depth <= 0` returns `400`. The API default depth is `min(2, MaxTraversalDepth)` and GraphRAG uses `DefaultMaxDepth` 2. Hitting a bound returns `truncated = true` with `truncationReason` `depth`, `nodes`, `edges` or `timeout`; a timeout (SQLSTATE `57014`) returns only the start node. Cycles are stopped with a path array. | Bounded work per request on CPU-only hardware. | Unbounded traversal; rejecting large depths | Large neighborhoods are partial and say so. |
| M10-A9 | Configuration / GraphRAG caps (spec deviation) | The spec's `Hemou:Retrieval:GraphRag:{ServerMaxDepth, MaxExpandedNodes, MaxExpandedEdges, QueryTimeoutSeconds}` are not added. Server caps are single-sourced in `Hemou:CodeKnowledge:Graph` and enforced by `IServiceGraphReadService`, which GraphRAG must go through (architecture test). `Hemou:Retrieval:GraphRag` holds only `Enabled`, `DefaultMaxDepth`, `MaxSeeds` and `MaxExpandedChunks`. | Two sets of caps could disagree, and GraphRAG cannot bypass the read service. | Duplicate caps per consumer | One place to tune traversal limits. |
| M10-A10 | Integration events (spec deviation) | No `ServiceGraphUpdated` event is introduced. | Retrieval reads the graph live through `IServiceGraphReadService` and keeps no projection, so the event would have no consumer. | Publish an unused event | Add the event when a projection or cache needs invalidation. |
| M10-A11 | Retrieval / GraphRAG seeds | The router adds `RoutingReason.ImpactIntent` (blast radius, what breaks if, who consumes/depends on/calls/uses, affected services, upstream/downstream of) targeting `code` + `api_specs`; manual scopes still win. `GraphRagExpander` extracts up to `MaxSeeds` terms (backticks, dotted names, PascalCase, kebab-case) and expands only when exactly one authorized node matches exactly. Unknown seeds add nothing; ambiguous seeds fall back to plain hybrid search. Direction is upstream (impact), or both when the question says "depends on"/"downstream". | Guessing between several candidate nodes would produce confident but wrong blast radii. | Expanding every candidate | Ambiguous questions get ordinary hybrid answers. |
| M10-A12 | Retrieval / Fusion & budget | Up to `MaxExpandedChunks` authorized edges become commit-pinned code-locator evidence hits, fused as one additional list in rank-only RRF (`k = 60`) within the unchanged 4096-token prompt budget. Authorized graph evidence counts as supporting evidence for abstention. | Graph hits have no comparable similarity score (ADR 0013 rank-only fusion). | Score normalization; a separate graph prompt section | Graph evidence competes with hybrid hits for context space. |
| M10-A13 | Conversation / Framing | Impact answers are framed as "potentially affected services within the indexed snapshot visible to you" (`StreamChatReplyHandler.GraphImpactFramingPhrase`), never as guaranteed breakage. Citation SSE events carry `graphSeedNodeId` for the Impact Explorer link. It is persisted in the citation locator JSONB and returned on history reload. The system prompt holds only static framing. The seed and service summary go in a nonce-delimited `service_graph_impact` untrusted block from `RagPromptBuilder`, because node names are repository-controlled. On reload and follow-up turns, graph-edge citations are re-verified by `CompositeCitationAclVerifier` → `IServiceGraphReadService.FilterAuthorizedEdgeIdsAsync`, which uses the same ACL as edge evidence. Revoked citations are redacted like chunk citations. | Static extraction misses dynamic, unindexed and hidden callers. Repository text must stay outside trusted instructions. | "Services that will break"; seed names in the system prompt | Users are told the answer is bounded by indexing and their access. |
| M10-A14 | API / Edge evidence staleness | `GET /api/graph/edges/{id}/evidence` reads the snippet from the immutable code snapshot at the edge's own commit with the caller's principals. If that snapshot is missing, it returns the edge with `stale = true` and no snippet, never text from another commit. | Citations must be commit-pinned (M8 convention). | Fall back to the latest commit | The UI shows a stale badge until the repository re-syncs. |
| M10-A15 | Known issue (M9, not fixed in M10) | SharpYaml rejects the flow scalar `[orders:write]` in `samples/repos/order-service/contracts/order-api.yaml` line 24 (`ContractDocumentReader` → `YamlAliasExpansionGuard`), so that file is skipped by both the M9 contract indexer and the M10 graph extractor. Order-service HTTP endpoints from that file are absent from the graph; client calls still create edges with inferred endpoint assertions. | Pre-existing M9 parser behaviour; fixing it is outside M10 scope. | Quote the scope in the sample; relax the guard | Order-service endpoint nodes show `inferred` provenance in the demo. |
| M10-A16 | Evaluation / US-7 cases | `eval/golden-dataset.json` and `eval/fixtures/frozen-embeddings.json` move to `1.2.0` with questions `q-071`–`q-076` (OrderPlaced blast radius, `OrderPlacedPayload` schema start, `OrderCreated` negative, unknown `OrderShipped` abstention, ambiguous seed fallback, Reader ACL abstention) and three contract chunks on frozen dimensions 12–14. The runner is unchanged, so graph semantics are expressed as expected evidence chunks, abstention and ACL. Affected-service sets and must-not-include rules are asserted by `ServiceGraphImpactIntegrationTests`, `GraphRagExpanderTests` and `ServiceGraphReadServiceTests`. | Keeps the eval schema stable; smoke mode uses frozen embeddings, not live graph traversal. | Extending the runner with graph expectation fields | Live evaluation still measures citation quality for US-7 questions. |

## M11 assumptions

| ID | Area | Assumption | Context / Rationale | Alternatives Considered | Impact |
| --- | --- | --- | --- | --- | --- |
| M11-A1 | Deployment / Topology | `v1.0.0` targets one VM running Docker Compose: the same digest-pinned images run locally and in production, with Caddy terminating TLS 1.2/1.3 and adding HSTS (ADR 0015). | Matches the PRD's single-tenant on-premises scope and keeps local/prod parity testable. | Kubernetes/Helm; Nginx TLS termination | Horizontal scaling and multi-instance state are out of scope for `v1.0.0`. |
| M11-A2 | Observability / Licensing | The bundled stack is OTel Collector, Prometheus, Alertmanager, Pushgateway and Aspire Dashboard. Grafana (AGPL) is not bundled; operators may attach their own. | Strictly permissive licences across every image. | Grafana/Loki/Tempo | Dashboards are Aspire/Prometheus UIs; alerting is rule-based. |
| M11-A3 | Load testing / Tooling | Load tests use Apache JMeter (Apache-2.0) run from a container. NBomber (commercial licence) and bundled k6 (AGPL) are excluded. | Permissive-only rule. | NBomber, k6 | Plans are `.jmx`; results are documented in `docs/capacity-and-sizing.md`. |
| M11-A4 | Load testing / Scope honesty | The benchmark VM had 1 vCPU and 4.8 GB. The 100-thread mixed run was the local ceiling; the 500-user scenario, CPU TTFT (M7 measured 3.52 s) and ≥ 50 pages/min ingestion were not verified locally. Production sizing figures are estimates and labelled as such. | Never report results that were not executed. | Extrapolated claims | A production-hardware run is required before claiming the 500-user SLOs. |
| M11-A5 | Load testing / Benchmark overrides | The benchmark lifted `Hemou:Security:RateLimit:*` to 10,000/min; with defaults, 94% of search requests correctly returned 429. | Measures service capacity rather than the per-user limiter. | Many distinct test users | Production keeps the default limits. |
| M11-A6 | Local OIDC | Local Compose serves Keycloak over HTTP; the startup validator accepts HTTP metadata only when `Mode=Local` and `Hemou:Deployment:AllowInsecureOidcMetadataInLocalMode=true`. Production always requires HTTPS metadata. | Local demo must run without a private CA while production stays fail-fast. | Self-signed Keycloak TLS locally | The opt-in is explicit and audited by the validator. |
| M11-A7 | Privacy / DSR deletion | Delete removes conversations, feedback and non-evidential workflow data or pseudonymizes the actor where records must be retained, redacts PII-tagged derived metadata and the search projection atomically, retains original blobs per policy, and tombstones audit payloads (`AuditPayloadTombstonedV1`) so `VerifyAuditChain` stays valid. Requests are self-only or audited Admin. | GDPR Art. 17 balanced against evidential retention and hash-chain integrity. | Hard-deleting audit rows (breaks chain) | Retained evidence is pseudonymized, not erased. |
| M11-A8 | Evaluation / Container runs | The API image does not contain `eval/` or `samples/`; in-container evaluation requires mounting both read-only. | The demo corpus and golden dataset do not belong in a production image. | Copying them into the image | CI `eval-smoke` and local runs are unaffected. |
| M11-A9 | Operations / Health latency | When Ollama is slow, `/health` latency approaches the AI health timeout (observed ~5 s under load). | The AI provider check is synchronous. | Cached health checks | Load balancer probes should use generous timeouts or liveness-only endpoints. |
| M11-A10 | Scaling / Deferred | The approval SSE replay buffer (`M5-A6`) and the tool rate limiter (`LA-14`) remain in-memory and single-instance. | Consistent with the single-VM topology. | Redis/Postgres-backed state | Must be externalized before running more than one API instance. |
| M11-A11 | DR / Recovery objectives | Local backup/restore and chaos recovery were measured (API 9–11 s, PostgreSQL 14 s, Caddy 19 s). Host-loss RTO of 2 h and production PITR are documented targets still to be drilled on real infrastructure. | Local Docker cannot simulate host loss. | — | Recorded in `docs/runbooks/dr-drill.md` §4. |
| M11-A12 | Privacy / Principal forms | DSR matching covers both the raw subject and the canonical `user:<sub>` principal (`DataSubjectPrincipals.ForSubject`). Removing a sole ACL grant leaves a `dsr-erased:` deny-all pseudonym, because `allowed_principals` must be non-empty. | Persisted ACLs, workflows and audit entries use the canonical form. | Normalizing stored principals by migration | Documents only the subject could see stay inaccessible to everyone. |
| M11-A13 | Privacy / Accountability record | The erasure request's own audit trail (`resource_id = dsr:<id>`) is kept after the tombstone; aliases are stripped and the payload follows normal payload retention. DSR request rows are purged hourly by `DsrRetentionWorker` after `DsrRecordRetentionDays`. | GDPR Art. 5(2) accountability for the erasure itself. | Erasing the request record immediately | The request record is the only retained link to the subject. |
| M11-A14 | Operations / Backup gate scope | The validator requires `PreMigrationBackupRequired=true` whenever `RunMigrationsOnStartup=true` outside Development, except `Mode=Local`, where disposable data makes the gate optional. | Fail-fast for production without blocking local demos. | Enforcing in Local mode | Local operators may opt in. |
| M11-A15 | Load testing / Search label | `search.jmx` measures document-catalog search (`GET /api/documents`, ILIKE over metadata), not hybrid retrieval; hybrid-retrieval latency comes from the M7 100k-chunk benchmark (p95 108 ms c1 / 520 ms c4). | Prevents overstating what the JMeter run measured. | Re-running JMeter against chat retrieval on 1 vCPU | A production-hardware hybrid run is still recommended. |
| M12-A1 | Data classification (D1) | `admin_sources` adds `data_classification` (`Public`, `Internal`, `Confidential`, `Restricted`, default `Internal`) and `allow_external_ai_egress` (default `false`); documents inherit source classification with no per-document override. | Domain previously had no classification concept; source-level policy prevents accidental egress. | Per-document classification | External egress is allowed only when opted-in AND `Public`/`Internal`. |
| M12-A2 | Secret references (D2) | `ISecretResolver` resolves `env:NAME` and `file:NAME` references only; encrypted-at-rest DB secrets via DataProtection are deferred; `ProductionConfigStartupValidator` warns if legacy `Hemou:Ai:ApiKey` is set outside `Development`. | Zero plaintext keys in DB, logs, traces, errors, or outbox without introducing key-ring complexity. | DataProtection encrypted DB secrets | Operators supply secrets via environment variables or mounted secret files. |
| M12-A3 | Denied egress & scope (D3, D4) | Denied egress falls back to local Ollama/Tesseract when configured, or fails closed (`external_egress_denied`); embeddings never fall back across differing dimensions; M12 routes ingestion stages only (chat/RAG unchanged). | Preserves vector-space integrity and keeps chat behavior untouched. | Cross-dimension fallback | Binding-time and runtime dimension guards reject mismatched providers. |
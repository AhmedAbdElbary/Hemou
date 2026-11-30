# M1: Ingestion Core and Open File Model

---

## 1. Target

- **Goal and business value:** Build Hemou's durable, format-agnostic ingestion pipeline and content-addressed blob store so any file can be safely stored at L0, parsed into structured L2 blocks (PDF, Markdown, plain text), chunked with ACL propagation, embedded into PostgreSQL + pgvector, and browsed in a read-only document library—while closing all seven Phase 0 carry-over fixes (L1–L7) and laying clean hooks for M2 document intelligence.
- **User stories covered:**
  - Enables **US-6** foundation (format registry and re-processing from blob store via config/admin endpoint; full admin UI in M7).
  - Enables corpus ingestion required for **US-1**, **US-2**, **US-3**, **US-4**.
- **Release tag:** `v0.2.0`
- **In-scope PRD requirement IDs (primary owner — 32 IDs):**
  - Open file-type model: `FT-1`, `FT-2`, `FT-3`, `FT-4`, `FT-5`, `FT-6` (M1 formats: PDF, Markdown, plain text; extended in M7–M9), `FT-8`
  - Blob store: `BS-1`, `BS-2`, `BS-3`, `BS-4`
  - Ingestion: `FR-ING-1`, `FR-ING-2` (local-folder connector; upload deferred to M4 auth), `FR-ING-3`, `FR-ING-4`, `FR-ING-5`, `FR-ING-6`, `FR-ING-7`
  - Document library: `FR-LIB-1` (Partial in M1: read-only browse, search, source/status/level filters, paging, sorting; M2 adds type, metadata, and revision filters)
  - Administration: `FR-ADM-2` (ingestion jobs status/counts/failures/re-process), `FR-ADM-3` (system health across DB, pgvector, AI, blob store, workers, queue depth)
  - Configuration, security & quality: `NFR-CFG-1` (completes `docs/configuration.md`; builds on M0 `ValidateOnStart`), `NFR-SEC-3`, `QA-1` (Partial in M1: unit, Testcontainers integration, API, Angular unit foundations; Playwright e2e grows per milestone), `QA-4` (base CI pipeline: restore, build warnings-as-errors, dotnet/Testcontainers tests, web lint/test/build, secret & dependency scans, Docker build; M6 extends with eval smoke test), `QA-5` (first milestone delivered via PR to `develop` + review + release tag)
  - Portfolio & docs: `PG-1` (full-stack Compose + README ≤3-command quick start + CI badges), `PG-2`, `PG-4` (base GitHub Actions CI; M6 extends with eval smoke test), `PG-5` (CHANGELOG, conventional commits, milestone release tag; includes follow-up to tag M0 `v0.1.0` at `00c4601` and publish release), `PG-6`, `PG-7`
- **Phase 0 carry-over fixes included:** `L1` (empty embedding → 503 on `/api/health/ai`), `L2` (never expose internal AI URL), `L3` (UI treats SSE close without `done`/`error` as error), `L4` (`docker-compose.yml` fails fast on missing `${HEMOU_*}`), `L5` (Ollama memory env vars in `.env`), `L6` (`ConnectionStrings:Hemou` from user-secrets/env vars only; fail fast if missing), `L7` (README quick start + `crypto.randomUUID` HTTPS/localhost note).
- **Explicitly out of scope:**
  - HNSW vector index creation (deferred to M3)
  - Document classification beyond default `Generic`, title-block/header/certificate extraction, revision grouping, and review queue (M2)
  - Hybrid search, reranking, RAG chat citations, and interactive document previews (M3)
  - Authentication, Keycloak, RBAC, and authenticated user file upload (M4)
  - Office/HTML/EML/ZIP/OCR parsers (M7)
  - Admin configuration UI screens (M7; M1 uses config + gated admin endpoints)

---

## 2. Entry criteria and dependencies

| Dependency | Requirement |
| :--- | :--- |
| Earlier milestones | M0 (`v0.1.0`) merged on `develop` (`00c4601`) |
| Infrastructure | PostgreSQL 17 + `pgvector` `0.8.7`, Ollama `0.40.18`; optional MinIO profile in Docker Compose |
| Models | Chat `llama3.2:3b`, Embeddings `qwen3-embedding:0.6b` (1024 dims), CPU-only (~4.8 GB Docker RAM) |
| Packages (Infrastructure / Application / Tests) | `Hemou.Domain` & `Hemou.SharedKernel`: zero vendor/framework SDKs; `Hemou.Application`: source-generated `Mediator` (MIT) + command validation; `Hemou.Infrastructure`: `EF Core` + `Npgsql` + `Pgvector.EntityFrameworkCore` (write-side aggregate repositories), `Dapper` (read-side CQRS queries), `DbUp` (single schema owner; EF Core never generates migrations), `UglyToad.PdfPig`, `Markdig`, S3 client (optional MinIO); Tests: `Testcontainers.PostgreSql`, `NetArchTest.Rules` or `ArchUnitNET` (permissive license) |
| Test & demo data | Small synthetic `samples/knowledge/` set committed (3 engineering Markdown docs, 1 digital PDF, 1 unsupported file) wired to a `docs-dev` source in `appsettings.Development.json`; full synthetic corpus generator stays in M2 |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits. All `.cs` files obey PRD section 11 (one type per file, inward-only dependencies `Api -> Application -> Domain`, `Domain` free of framework/vendor SDKs, aggregates mutated only via domain methods, validated options with `ValidateOnStart`, new `private static` methods after public methods).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C0** | **DDD + Clean Architecture restructuring (zero behavior change)** | `Hemou.slnx`, `src/Hemou.SharedKernel/`, `src/Hemou.Domain/`, `src/Hemou.Application/`, `src/Hemou.Infrastructure/`, `src/Hemou.Api/`, `tests/Hemou.Architecture.Tests/` | Split `Hemou.Core` into `Hemou.SharedKernel` (`AggregateRoot`, `IDomainEvent`, `Result`, `DomainError`, `Principal`, `AccessControlList`), `Hemou.Domain` (`Knowledge/SourceLocator`, `Knowledge/KnowledgeSourceKind`, `Retrieval/IndexProfile`), and `Hemou.Application` (`Knowledge/IKnowledgeSourceConnector`, `Conversation/StreamChatReplyCommand`, `Conversation/ChatStreamEvent`, `IUnitOfWork`, command validation + logging + UoW transaction pipeline behaviors via MIT source-generated `Mediator`); wire post-commit in-process domain event dispatcher; **all existing M0 endpoints keep identical behavior** | — | `Hemou.Architecture.Tests`: inward layer direction (`Api -> Application -> Domain`, `Infrastructure -> Application/Domain`), Domain purity (no vendor/EF/ASP.NET refs), zero cross-context Domain/Application coupling; verify M0 chat & health endpoints unchanged | **Flag (>5 files / >200 lines):** one-time project split & DDD foundation with zero behavior change |
| **C1a** | Phase 0 carry-over fixes (L1–L6) | `src/Hemou.Api/`, `src/Hemou.Infrastructure/Ai/`, `web/src/app/core/chat/`, `docker-compose.yml`, `.env.example` | `DatabaseOptions` (validates `ConnectionStrings:Hemou` from user-secrets/env only); `/api/health/ai` empty-embedding → 503 guard; internal AI URL redaction; Angular SSE premature-EOF error handling; Compose fail-fast `${HEMOU_*}` and Ollama memory env vars | `ConnectionStrings:Hemou` (env/user-secrets only), `OLLAMA_MAX_LOADED_MODELS`, `OLLAMA_NUM_PARALLEL`, `OLLAMA_KEEP_ALIVE`, `OLLAMA_FLASH_ATTENTION`, `OLLAMA_KV_CACHE_TYPE` | Angular unit test for L3 | Within budget (5 prod files) |
| **C1b** | Backend test project scaffolding & L1/L2/L6 tests | `Hemou.slnx`, `tests/Hemou.Domain.Tests/`, `tests/Hemou.Application.Tests/`, `tests/Hemou.Infrastructure.Tests/`, `tests/Hemou.Api.Tests/` | Test project setup (`xUnit`, `Testcontainers.PostgreSql`, `WebApplicationFactory`) | — | Unit/API tests for L1, L2, L6 | Tests/scaffolding only |
| **C2** | Persistence foundation, DbUp schema & EF Core / Dapper CQRS wiring | `src/Hemou.Infrastructure/Persistence/`, `src/Hemou.Api/` | `DbMigrationRunner` (single schema owner via embedded DbUp SQL scripts), `HemouWriteDbContext` (EF Core + Npgsql mapping existing DbUp tables; **never generates migrations**), `EfCoreUnitOfWork` (commits transaction & dispatches domain events post-commit), `IDbConnectionFactory` / `NpgsqlConnectionFactory` (Dapper read side); tables: `blobs` (SHA-256 key, size, mime, ref count), `documents` (level, status, `document_type` default `Generic`, `metadata` JSONB + GIN index, parser/extractor versions, warnings, ACL, content hash, embedding model, profile, unique `(source, external_id)`), `chunks` (Retrieval projection: content, locator JSONB, `embedding` as `vector` **without fixed dimension** validated in code against profile, `embedding_model`, `fts_config`, generated `tsvector` + GIN index, `allowed_principals` GIN index, profile, unique `(document_id, ordinal)`, **no HNSW index yet**), `ingestion_jobs` (queue state, progress counters, timestamps, error message, partial unique index allowing at most one `Queued` or `Running` job per source) | `Hemou:Persistence:RunMigrationsOnStartup` (`false` in base config, `true` in Development) | Testcontainers integration tests: migrations idempotent, EF Core mappings align with DbUp schema, GIN indexes & unique constraints enforced, no HNSW index yet | **Flag (>5 files / >200 lines):** schema + EF Core write context + Dapper read factory + UoW form one atomic persistence slice |
| **C3** | Content-addressed blob store & `StoredBlob` aggregate (local FS + optional MinIO) | `src/Hemou.Domain/Knowledge/`, `src/Hemou.Application/Knowledge/`, `src/Hemou.Infrastructure/Knowledge/Storage/` | Domain: `StoredBlob` aggregate (`BlobHash`, `ByteSize`, `MimeType`, `ReferenceCount` invariant), `IStoredBlobRepository`; Application: `IBlobStore` port, `BlobDescriptor`; Infrastructure: `BlobStoreOptions`, `LocalFileSystemBlobStore`, `S3BlobStore` (MinIO/S3-compatible), `EfStoredBlobRepository`, `BlobGarbageCollector` | `Hemou:BlobStore:Provider`, `Hemou:BlobStore:LocalRootPath`, `Hemou:BlobStore:S3:*` | Domain unit tests for `StoredBlob` ref-count invariant; infrastructure tests for SHA-256 deduplication, path-traversal guard, GC safety | **Flag (>5 files):** one type per file across Domain aggregate, Application port, and 2 storage providers |
| **C4** | Open file-type model: format registry, magic-byte sniffer & safety limits | `src/Hemou.Domain/Knowledge/Formats/`, `src/Hemou.Application/Knowledge/Formats/`, `src/Hemou.Infrastructure/Knowledge/Formats/` | Domain VOs: `FormatDefinition`, `SniffResult`; Application ports: `IContentSniffer`, `IFormatRegistry`; Infrastructure: `FormatRegistryOptions`, `MagicByteContentSniffer`, `ConfiguredFormatRegistry`; practical resource guards (max bytes, max pages, per-document timeout, streaming enumeration) | `Hemou:Formats:DeniedExtensions`, `Hemou:Formats:DeniedMimeTypes`, `Hemou:Formats:DefaultMaxBytes`, `Hemou:Formats:ParseTimeoutSeconds`, `Hemou:Formats:Rules` | Unit tests: magic-byte detection vs spoofed extension warning, denied executable stored at L0 only or rejected, disabled format → `Unsupported` (L0) | **Flag (>5 files):** one type per file for VOs, ports, registry, sniffer, and options |
| **C5** | Pure parser plugin contract & M1 parsers (PDF, Markdown, plain text) + M2 hooks | `src/Hemou.Domain/Knowledge/Parsing/`, `src/Hemou.Application/Knowledge/Parsing/`, `src/Hemou.Infrastructure/Knowledge/Parsing/` | Domain VOs: `ParsedDocument` (blocks, attributes, warnings, in-memory `PageLayout` with page size, rotation, word bounding boxes), `ParsedBlock` (`Heading`, `Paragraph`, `Table`, `List`, `Header`, `Footer`), `BlockLocator`, `PageLayout`, `WordBoundingBox`, `TextSanitizer`; Application port: `IDocumentParser`; Infrastructure: `PdfPigDocumentParser` (repeated headers/footers detected only when page count ≥ `HeaderFooterMinPages`, default 3; no-text-layer PDF → `NeedsOcr` with no chunks; encrypted/corrupt PDF → `Failed` with safe message), `MarkdigDocumentParser`, `PlainTextDocumentParser` | `Hemou:Parsing:HeaderFooterMinPages` (default 3), `Hemou:Parsing:HeaderFooterRepeatThreshold` | Unit tests: PDF repeated headers/footers (≥3 pages vs <3 pages), no-text-layer PDF → `NeedsOcr`, corrupt/encrypted PDF → `Failed`, `PageLayout` + word bboxes in memory, Markdown hierarchy, plain text sanitization, timeout enforcement | **Flag (>5 files / >200 lines):** contract VOs + 3 concrete parsers in one cohesive slice |
| **C6** | Profile-driven chunking, M2 seams, `ChunkProjection` writer & batched embeddings | `src/Hemou.Domain/Knowledge/`, `src/Hemou.Domain/Retrieval/`, `src/Hemou.Application/Retrieval/`, `src/Hemou.Infrastructure/Retrieval/` | Domain: `IndexProfile` VO (Retrieval), `ITokenCounter` (`chars / 3.5` + safety margin), `IDocumentClassifier` seam (default `GenericDocumentClassifier` returns `Generic`), `IDocumentChunker`, `IChunkerRegistry` (dispatches by `document_type`, falls back to `Generic`); Application: `IChunkIndexWriter` (Retrieval owns `ChunkProjection`—never inside `Document` aggregate), `IBatchEmbeddingService`; Infrastructure: `IndexProfileOptions` (`docs` profile validated against `Hemou:Ai`), `StructureAwareChunker` (400/512/50 intra-section; excludes `Header`/`Footer`; embedding text = title + section path + content), `BatchEmbeddingService` (validates vector dim against profile), `PostgresChunkIndexWriter` (atomic replace/ACL-sync/delete on Knowledge integration events) | `Hemou:Knowledge:IndexProfiles:docs:{EmbeddingModel, EmbeddingDimensions, FullTextConfig, Chunking:{TargetTokens, MaxTokens, OverlapTokens}}`, `Hemou:Ingestion:EmbeddingBatchSize` | Unit tests: profile validation mismatch fails startup, token budget & intra-section overlap, header/footer exclusion, dimension mismatch fails cleanly, default classifier returns `Generic` | **Flag (>5 files):** one type per file across Retrieval VOs, chunker registry, embedder, and projection writer |
| **C7** | `Document` & `IngestionJob` aggregates, local-folder connector, durable queue & worker | `src/Hemou.Domain/Knowledge/`, `src/Hemou.Application/Knowledge/`, `src/Hemou.Infrastructure/Knowledge/Ingestion/`, `samples/knowledge/` | Domain: `Document` aggregate (enforces non-empty ACL, status/level transitions, metadata cannot mutate ACL), `IngestionJob` aggregate (state machine, monotonic counters), `IDocumentRepository`, `IIngestionJobRepository`, domain events (`DocumentStoredAtL0`, `DocumentParsed`, `DocumentAclUpdated`, `DocumentDeleted`); Application: `StartIngestionJobCommand`, `ReprocessDocumentsCommand`, integration events (`DocumentReadyForIndexing`, `DocumentAclChanged`, `DocumentRemovedFromIndex`); Infrastructure: `IngestionOptions` (required non-empty `AllowedPrincipals`, `EnableAdminEndpoints`, `DevelopmentPrincipals` deny-by-default), `LocalFolderConnector`, `EfDocumentRepository`, `EfIngestionJobRepository`, `IngestionWakeupChannel`, `IngestionWorker` (`FOR UPDATE SKIP LOCKED`, crash recovery, incremental skip on hash+model+profile, ACL-only update with 0 embedding calls, atomic re-index via Retrieval `IChunkIndexWriter`, deletion reconciliation, corrupt/encrypted doc fails individually while job continues, blob-store re-processing, outdated parser flagging); synthetic `samples/knowledge/` (3 engineering Markdown docs, 1 digital PDF, 1 unsupported file) + `docs-dev` source in `appsettings.Development.json` | `Hemou:Ingestion:EnableAdminEndpoints` (default `false`), `Hemou:Ingestion:DevelopmentPrincipals` (default empty = deny-by-default), `Hemou:Ingestion:WorkerPollIntervalSeconds`, `Hemou:Ingestion:MaxConcurrency`, `Hemou:Ingestion:Sources` | Domain unit tests for `Document` & `IngestionJob` invariants; Testcontainers tests: SKIP LOCKED claim, duplicate active job rejected, crash resume, unchanged file → 0 embedding calls, ACL-only change → 0 embedding calls, modified file atomic swap, deleted file reconciliation, corrupt PDF fails document while job finishes, blob-store re-process | **Flag (>5 files / >200 lines):** core Knowledge aggregates, repositories, commands, and worker loop |
| **C8** | Gated ingestion/library/download APIs (CQRS read handlers) & full system health | `src/Hemou.Application/Knowledge/Queries/`, `src/Hemou.Infrastructure/Knowledge/Queries/`, `src/Hemou.Api/Endpoints/` | **All knowledge, library, download, and ingestion endpoints mapped ONLY when `Hemou:Ingestion:EnableAdminEndpoints` is `true` (Development only); otherwise unmapped → HTTP 404.** Application queries & Dapper read handlers: `ListDocumentsQuery`, `GetDocumentDetailQuery`, `DownloadDocumentQuery`, `ListIngestionJobsQuery`; endpoints dispatching via `Mediator`: `POST /api/ingestion/jobs` (`409 Conflict` ProblemDetails on duplicate active job), `GET /api/ingestion/jobs`, `GET /api/ingestion/jobs/{id}`, `POST /api/knowledge/documents/reprocess`, `GET /api/knowledge/documents` (paged, sortable, filtered by source/status/level/search + pre-M4 ACL check against `DevelopmentPrincipals`), `GET /api/knowledge/documents/{id}`, `GET /api/knowledge/documents/{id}/download` (streamed through API after ACL check), `GET /api/health` (always mapped: DB, pgvector, AI, blob store, workers, queue depth) | Uses `Hemou:Ingestion:EnableAdminEndpoints`, `Hemou:Ingestion:DevelopmentPrincipals` | API integration tests: all gated endpoints return 404 when flag is `false`, `POST /api/ingestion/jobs` returns 409 on duplicate active job, ACL deny-by-default blocks unauthorized download/detail, health reports degraded components safely | **Flag (>5 files):** CQRS query handlers + endpoint groups + health aggregators |
| **C9** | Read-only Angular document library & job status view | `web/src/app/features/library/`, `web/src/app/features/jobs/`, `web/src/app/core/knowledge/` | `DocumentLibraryService`, `IngestionJobsService`, `DocumentSummary`, `DocumentDetail`, `IngestionJobSummary`, `DocumentLibraryComponent` (browse, filter by source/status/level, search by name, pagination, sort, download trigger), `IngestionJobsComponent` (job status list, progress counts, failures, trigger/re-process actions), navigation shell linking Chat, Library, and Jobs | `web/src/environments/*` | Angular unit tests for services and components | **Flag (>5 files):** two feature views + typed models + services |
| **C10** | Full-stack Docker Compose & base GitHub Actions CI (`PG-1`, `PG-4`, `QA-4`) | `src/Hemou.Api/Dockerfile`, `web/Dockerfile`, `docker-compose.yml`, `.github/workflows/ci.yml` | Dockerfiles for `Hemou.Api` and `web` added to `docker-compose.yml` so full stack starts in ≤3 commands (`docker compose up -d` + model pull); GitHub Actions CI running restore, build (warnings as errors), `dotnet test` (including architecture & Testcontainers tests), web lint/test/build, secret scan, dependency scan, and Docker image build | Compose `HEMOU_*` env vars | CI workflow green on PR; fresh-checkout ≤3-command smoke test | Within budget (4 infra/CI files) |
| **C11** | Portfolio docs, ADRs, CHANGELOG & repo governance (`PG-1`, `PG-2`, `PG-5`, `PG-6`, `PG-7`, `NFR-CFG-1`, `L7`) | `README.md`, `CHANGELOG.md`, `docs/`, `.github/` | `README.md` (pitch, CI/license/.NET/Angular badges, Mermaid architecture, ≤3-command quick start, `crypto.randomUUID` HTTPS/localhost note, feature list, tech stack, roadmap, docs links), `CHANGELOG.md` (covering `v0.1.0` + `v0.2.0`; includes release follow-up to tag `v0.1.0` at `00c4601` and publish GitHub Release), `docs/architecture.md`, `docs/configuration.md`, `docs/security.md`, ADRs `0001-ddd-clean-architecture-modular-monolith.md`, `0002-mediator-library-choice.md`, `0003-cqrs-efcore-write-dapper-read-dbup.md`, `0004-open-file-model-blob-store.md`, `0005-postgres-skip-locked-queue.md`, `.github/ISSUE_TEMPLATE/*`, `.github/pull_request_template.md`, `CONTRIBUTING.md`, `SECURITY.md`, `CODE_OF_CONDUCT.md`, `.github/dependabot.yml` | Documents all `Hemou:*` and `HEMOU_*` keys | Verify docs match config schema and quick start works in ≤3 commands | Docs/governance only |

---

## 4. Domain design

| Aspect | M1 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `SharedKernel`, `Knowledge` (write + read), `Retrieval` (index projection write), `Conversation` (M0 migration only) |
| **Aggregates & invariants** | **`StoredBlob`** (`Knowledge`): SHA-256 content-addressed immutable bytes; cannot be deleted while `ReferenceCount > 0`.<br/>**`Document`** (`Knowledge`): non-empty `AccessControlList` (deny-by-default); valid `ProcessingLevel`/`DocumentStatus` transitions only; metadata never mutates ACL.<br/>**`IngestionJob`** (`Knowledge`): `Queued -> Running -> Completed/Failed`; at most one active (`Queued`/`Running`) job per source; monotonic progress counters. |
| **Read/Index projection** | **`ChunkProjection`** owned by `Retrieval` (NOT inside `Document`): stores chunk text, `BlockLocator`, unfixed `vector`, `embedding_model`, `fts_config`, generated `tsvector`, and ACL copy; rebuilt atomically on Knowledge integration events. |
| **Value objects** | `Principal`, `AccessControlList`, `Result`, `DomainError` (`SharedKernel`); `BlobHash`, `SourceLocator`, `KnowledgeSourceKind`, `ContentHash`, `FormatDefinition`, `ParsedDocument`, `ParsedBlock`, `BlockLocator`, `PageLayout`, `VersionStamp` (`Knowledge`); `IndexProfile` (`Retrieval`). |
| **Domain & integration events** | Domain events (dispatched post-commit in same UoW): `BlobStored`, `DocumentStoredAtL0`, `DocumentParsed`, `DocumentAclUpdated`, `DocumentDeleted`, `IngestionJobCompleted`. Integration events (`Knowledge -> Retrieval`): `DocumentReadyForIndexing`, `DocumentAclChanged`, `DocumentRemovedFromIndex`. |
| **Commands / Queries (Mediator)** | Commands: `StartIngestionJobCommand`, `ReprocessDocumentsCommand`, `StreamChatReplyCommand` (migrated from M0). Queries (Dapper read side): `ListDocumentsQuery`, `GetDocumentDetailQuery`, `DownloadDocumentQuery`, `ListIngestionJobsQuery`. |
| **Repositories (EF Core write)** | `IStoredBlobRepository`, `IDocumentRepository`, `IIngestionJobRepository` (schema owned by DbUp; EF Core never generates migrations). |
| **Context boundary rules** | `Knowledge` never writes directly to `Retrieval` tables; `Retrieval` updates `ChunkProjection` via `IChunkIndexWriter` in response to Knowledge integration events. Architecture tests enforce inward dependencies and zero cross-context Domain/Application references. |

---

## 5. Workflow

### (a) M1 Runtime Flow

```mermaid
flowchart TD
    CFG[Source Config + AllowedPrincipals] --> JOB[POST /api/ingestion/jobs<br/>or Reprocess]
    JOB --> Q[(Postgres ingestion_jobs<br/>FOR UPDATE SKIP LOCKED)]
    JOB -. wake-up signal .-> CH[Channel Signal]
    CH --> W[IngestionWorker]
    Q --> W

    W --> CONN[LocalFolderConnector<br/>or Blob Store for Reprocess]
    CONN --> BLOB[(Blob Store<br/>SHA-256 Local FS / MinIO)]
    BLOB --> SNIFF[Magic-Byte Sniffer + Format Registry]

    SNIFF -->|Denied / Unknown / Disabled| L0[Store L0: Unsupported<br/>Searchable by name & ACL]
    SNIFF -->|Supported PDF / MD / TXT| PARSE[Pure Parser Plugin<br/>PdfPig / Markdig / PlainText]

    PARSE --> CLS[IDocumentClassifier<br/>M1 default: Generic]
    CLS --> CHUNK[Chunker Registry -> StructureAwareChunker<br/>400 target / 512 max / 50 overlap in-section<br/>Header/Footer excluded]
    CHUNK --> EMB[BatchEmbeddingService<br/>qwen3-embedding:0.6b, 1024 dims]
    EMB --> TX[(Atomic Postgres Transaction<br/>documents + chunks + ACL copy)]
    TX --> LIB[Angular Read-Only Document Library<br/>& Streamed Download API]
```

### (b) Delivery Workflow

```mermaid
flowchart LR
    T[Teacher explains concepts] --> L[Learner hands M1 spec to Implementing Agent]
    L --> B[Agent works on feature/m1-ingestion-core-open-file-model]
    B --> R[Review session]
    R --> F[Fixes applied]
    F --> PR[PR to develop]
    PR --> TAG[Release tag v0.2.0]
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Reviews concepts (blob store, SKIP LOCKED, chunking, ACL propagation), delegates commits C1–C10, runs demo & signs off PR |
| **Teacher / Coordinator** | Explains ingestion/storage trade-offs, audits M1 spec and PR against PRD and M2 hooks |
| **Implementing agent** | Implements C1–C10 on `feature/m1-ingestion-core-open-file-model` with tests and zero warnings |
| **Reviewer** | Verifies security (no secrets, ACL on chunks, magic-byte sniffing, gated admin endpoints), M2 hooks, and incremental skip guarantees |

---

## 6. Acceptance criteria

| AC ID | Given / When / Then | PRD IDs | Verification |
| :--- | :--- | :--- | :--- |
| **AC-M1-1** | **Given** Phase 0 carry-over fixes are applied, **When** Ollama returns an empty embedding vector on `GET /api/health/ai` or `ConnectionStrings:Hemou` is missing at startup or a `${HEMOU_*}` Compose variable is unset, **Then** `/api/health/ai` returns 503 without exposing internal URLs, API startup fails fast, Compose fails fast, and the Angular client reports an error when an SSE stream closes without `done`/`error`. | `FR-ADM-3`, `NFR-SEC-3`, `NFR-CFG-1` (L1–L6) | Unit, API, Angular unit, manual |
| **AC-M1-2** | **Given** two files with identical byte content in different folders, **When** both are ingested, **Then** the blob store writes the content once under its SHA-256 hash, increments reference tracking, and deletes the blob only after all referencing documents are removed. | `BS-1`, `BS-2`, `BS-3` | Unit, integration (Testcontainers) |
| **AC-M1-3** | **Given** a file whose extension is `.pdf` but whose magic bytes are a ZIP or executable, **When** ingested, **Then** content sniffing detects the true MIME type, logs a mismatch warning, and denied/unknown/disabled types are stored at L0 with status `Unsupported` and never executed. | `FT-1`, `FT-2`, `FT-3`, `FT-8` | Unit, integration (Testcontainers) |
| **AC-M1-4** | **Given** a digital PDF with repeated headers/footers (≥3 pages), a <3-page PDF, a no-text-layer PDF, an encrypted or corrupt PDF, a Markdown file with nested headings, and a plain text file with control characters, **When** parsed and chunked, **Then** parsers run purely within max-bytes/max-pages/timeout guards; repeated headers/footers (≥`HeaderFooterMinPages`) are emitted as `Header`/`Footer` blocks excluded from body chunks; <3-page PDFs treat all lines as body text; no-text-layer PDFs get status `NeedsOcr` with no chunks; corrupt/encrypted PDFs mark that document `Failed` with a safe message while the job continues; `PageLayout` + word bboxes are populated in memory; text is sanitized; chunks obey profile budgets (400/512/50 intra-section) via `ITokenCounter`; and embedding text includes title + section path + content. | `FT-5`, `FT-6`, `FR-ING-5`, `FR-ING-6`, `FR-ING-7` | Unit, integration (Testcontainers) |
| **AC-M1-5** | **Given** an already-indexed source, **When** ingestion runs again with (a) unchanged files, (b) ACL-only config changes, (c) a modified file, and (d) a deleted file, **Then** (a) triggers 0 embedding calls, (b) updates document and chunk ACLs with 0 embedding calls, (c) atomically replaces chunks, and (d) removes the deleted document and reconciles blob references. | `FR-ING-1`, `FR-ING-2`, `FR-ING-4`, `FR-ING-5` | Integration (Testcontainers) |
| **AC-M1-6** | **Given** queued ingestion jobs, a duplicate `POST /api/ingestion/jobs` for a source with an active `Queued`/`Running` job, and a simulated worker crash mid-job, **When** workers claim jobs with `FOR UPDATE SKIP LOCKED` and restart, **Then** the duplicate `POST` returns `409 Conflict` ProblemDetails, no job runs twice concurrently, stalled jobs resume cleanly, and progress counters remain accurate. | `FR-ING-3`, `FR-ADM-2` | Integration (Testcontainers), API |
| **AC-M1-7** | **Given** documents already stored in the blob store (including L0 `Unsupported` files or files parsed with an older parser version), **When** an admin triggers re-processing after enabling a format or bumping parser version, **Then** affected documents are flagged outdated and re-processed from the blob store without re-fetching from the source. | `FT-4`, `FR-ADM-2` | Integration (Testcontainers), API |
| **AC-M1-8** | **Given** M2 hooks and schema invariants in M1, **When** documents and chunks are persisted, **Then** `documents.document_type` defaults to `Generic` via `IDocumentClassifier`, `documents.metadata` is JSONB with a GIN index, `chunks.embedding` is an unfixed `vector` validated against profile `EmbeddingDimensions`, `chunks.embedding_model`, `chunks.fts_config`, generated `tsvector` + GIN index, `chunks.allowed_principals` GIN index, unique `(source, external_id)` and `(document_id, ordinal)` all exist, no HNSW index exists yet, and metadata never modifies document or chunk ACLs. | `FR-ING-6`, `FR-ING-4` | Integration (Testcontainers), unit |
| **AC-M1-9** | **Given** `Hemou:Ingestion:EnableAdminEndpoints` is `false` (default), **When** any client calls ingestion, reprocess, document library, or download endpoints, **Then** those endpoints are not mapped and return HTTP `404`; and **When** enabled in Development, **Then** library and download endpoints enforce deny-by-default ACL filtering against configured `DevelopmentPrincipals`, stream bytes through the API, and never expose the blob store directly. | `BS-4`, `FR-ADM-2`, `NFR-SEC-3` | API (security) |
| **AC-M1-10** | **Given** `samples/knowledge/` is ingested via `docs-dev`, **When** a user opens the Angular Document Library and Jobs views, **Then** they can browse, search by name, filter by source/status/level, sort, paginate, inspect job status/progress, and download permitted files; and `GET /api/health` reports DB, pgvector, AI, blob store, workers, and queue depth. | `FR-LIB-1`, `FR-ADM-3`, `QA-1` | API, Angular unit, manual/demo |
| **AC-M1-11** | **Given** a fresh checkout and a PR to `develop`, **When** a developer runs the `README.md` quick start and GitHub Actions CI executes, **Then** the full stack (Postgres, Ollama, API, Angular web) starts in ≤3 commands, CI runs restore, build (warnings as errors), dotnet/architecture/Testcontainers tests, web lint/test/build, secret/dependency scans, and Docker builds, `docs/configuration.md` + ADRs `0001`–`0005` + governance files + `CHANGELOG.md` exist, `v0.1.0` is tagged at `00c4601`, and zero secrets exist in git history. | `PG-1`, `PG-2`, `PG-4`, `PG-5`, `PG-6`, `PG-7`, `NFR-CFG-1`, `NFR-SEC-3`, `QA-4`, `QA-5` (L7) | CI, manual / review |
| **AC-M1-12** | **Given** `Hemou.Architecture.Tests` runs in `dotnet test` and CI, **When** assemblies are analyzed, **Then** dependencies point inward only (`Api -> Application -> Domain`, `Infrastructure -> Application/Domain`), `Hemou.Domain` and `Hemou.SharedKernel` have zero framework or vendor SDK references, and no bounded context's Domain/Application references another context's internals. | `NFR-MAINT-1` | Unit (architecture tests) |
| **AC-M1-13** | **Given** domain aggregate methods on `Document`, `StoredBlob`, and `IngestionJob`, **When** callers attempt to construct a `Document` with an empty ACL, mutate a `Document` ACL via metadata, delete a `StoredBlob` with `ReferenceCount > 0`, or transition an `IngestionJob` illegally, **Then** the aggregate rejects the invalid operation and preserves its invariants. | `FR-ING-1`, `FR-ING-3`, `BS-3`, `NFR-MAINT-1` | Unit (Domain) |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Trusting file extensions instead of magic bytes | Malicious or mislabeled files hit the wrong parser or bypass deny lists | Sniff magic bytes first (`FT-2`); record mismatch warning; enforce denied list |
| Leaving `AllowedPrincipals` optional on sources | Accidental world-readable documents | Require non-empty `AllowedPrincipals` at config validation (`ValidateOnStart`); deny by default |
| Exposing knowledge, library, download, or ingestion endpoints before M4 auth | Unauthenticated callers can read/download documents or trigger ingestion DoS | Map ALL knowledge, library, download, and ingestion endpoints ONLY when `Hemou:Ingestion:EnableAdminEndpoints` is `true` (Development only); otherwise unmapped → HTTP 404. Enforce deny-by-default ACLs against configured `DevelopmentPrincipals` |
| Using `Channel<T>` as the durable job queue | Jobs lost on restart or crash | Persist jobs in Postgres with `FOR UPDATE SKIP LOCKED`; use `Channel` only as a wake-up nudge |
| Storing raw bytes in Postgres or serving blob paths directly | Database bloat and path-traversal / ACL bypass | Content-addressed blob store (`BS-1`); stream downloads only via API with ACL check (`BS-4`) |
| Logging extracted document text or connection strings | Sensitive enterprise data or credentials leak into logs | Enforce PRD rule 5: log IDs, counts, hashes, and safe error codes only |
| Creating HNSW index in M1 | Premature index maintenance overhead before retrieval tuning | Explicitly defer HNSW index to M3 |

---

## 8. Demo script and portfolio artifacts

- **Demo script:**
  1. Start the full stack (Postgres, Ollama, API, Angular web) in ≤3 commands from `README.md` (`docker compose up -d` + pull `llama3.2:3b` and `qwen3-embedding:0.6b`).
  2. Call `GET /api/health` → show healthy DB, pgvector, AI, blob store, workers, and queue depth.
  3. Trigger ingestion for the pre-configured `docs-dev` source (`samples/knowledge/`: 3 engineering Markdown docs, 1 digital PDF, 1 unsupported file).
  4. Show job progress counters completing; browse all four files in the Angular Document Library (three at L2 `Indexed`, one at L0 `Unsupported`).
  5. Re-run ingestion unchanged → show 0 embedding calls in logs/metrics.
  6. Update ACL in config and re-run → show ACL updated with 0 embedding calls.
  7. Trigger re-process from blob store → show re-processing succeeds even with source folder unavailable.
  8. Download an original file via the library UI.
- **Portfolio artifacts:**
  - `README.md` with pitch, badges, Mermaid architecture diagram, ≤3-command quick start, `crypto.randomUUID` note, feature list, tech stack, roadmap, and docs links.
  - Screenshot/GIF of the Document Library and ingestion job flow.
  - `docs/architecture.md`, `docs/configuration.md`, `docs/security.md`, ADRs 0001–0003, `CONTRIBUTING.md`, `SECURITY.md`, `CODE_OF_CONDUCT.md`, issue/PR templates, `.github/dependabot.yml`.

---

## 9. Risks and open questions

- **RAM pressure during batch embedding:** On ~4.8 GB Docker RAM (CPU-only), keeping both `llama3.2:3b` and `qwen3-embedding:0.6b` loaded may still spike memory during large PDF batches. Mitigate via `L5` Ollama env vars and small configurable `Hemou:Ingestion:EmbeddingBatchSize`.
- **In-process parser memory cap (`FT-8`):** .NET in-process parsing cannot hard-cap per-document heap allocation. Practical guards (max bytes, max pages, per-document timeout, streaming enumeration) mitigate risk in M1; out-of-process worker isolation is a future option if needed.
- **Resolved design decisions:**
  - Repeated header/footer detection runs only when page count ≥ `Hemou:Parsing:HeaderFooterMinPages` (default 3); below that, all lines are treated as body text.
  - Token budgeting uses a conservative character-based estimator (`characters / 3.5` + safety margin) behind `ITokenCounter` so `MaxTokens` is never exceeded; swapping in a real tokenizer is a later option.
  - User upload (`FR-LIB-3` / `FR-ING-2`) remains deferred to M4 authentication.
  - M0 follow-up: tag `v0.1.0` at `00c4601` and publish the initial GitHub Release as part of M1 release hygiene (`PG-5`).

---

## 10. Effort estimate

- **Estimated effort:** 30–40 hours (~4–5 weeks at 6–10 hours/week), increased by ~6–8 hours from the pre-DDD estimate to cover Commit C0 (`Hemou.Core` split into SharedKernel/Domain/Application, architecture tests, MIT `Mediator` pipeline, and EF Core write / Dapper read CQRS scaffolding).
- **Expected file count:** ~60–75 production files (layer projects, domain aggregates/VOs, CQRS handlers, SQL migrations, Angular components/services, Dockerfiles/CI, docs/templates) and ~24–32 test files (including `Hemou.Architecture.Tests`).

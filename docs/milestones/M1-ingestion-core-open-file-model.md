# M1: Ingestion Core and Open File Model

---

## 1. Target

- **Goal and business value:** Build Hemou's durable, format-agnostic ingestion pipeline and content-addressed blob store so any file can be safely stored at L0, parsed into structured L2 blocks (PDF, Markdown, plain text), chunked with ACL propagation, embedded into PostgreSQL + pgvector, and browsed in a read-only document library—while closing all seven Phase 0 carry-over fixes (L1–L7) and laying clean hooks for M2 document intelligence.
- **User stories covered:**
  - Enables **US-6** foundation (format registry and re-processing from blob store via config/admin endpoint; full admin UI in M7).
  - Enables corpus ingestion required for **US-1**, **US-2**, **US-3**, **US-4**.
- **Release tag:** `v0.2.0`
- **In-scope PRD requirement IDs (primary owner — 27 IDs):**
  - Open file-type model: `FT-1`, `FT-2`, `FT-3`, `FT-4`, `FT-5`, `FT-6` (M1 formats: PDF, Markdown, plain text; extended in M7–M9), `FT-8`
  - Blob store: `BS-1`, `BS-2`, `BS-3`, `BS-4`
  - Ingestion: `FR-ING-1`, `FR-ING-2` (local-folder connector; upload seam deferred to M4 auth), `FR-ING-3`, `FR-ING-4`, `FR-ING-5`, `FR-ING-6`, `FR-ING-7`
  - Document library: `FR-LIB-1` (read-only browse, search, filter, paging, sorting)
  - Administration: `FR-ADM-2` (ingestion jobs status/counts/failures/re-process), `FR-ADM-3` (system health across DB, pgvector, AI, blob store, workers, queue depth)
  - Security & quality: `NFR-SEC-3`, `QA-1` (unit, Testcontainers integration, API, Angular unit test foundations)
  - Portfolio & docs: `PG-1`, `PG-2`, `PG-6`, `PG-7`
- **Phase 0 carry-over fixes included:** `L1` (empty embedding → 503 on `/api/health/ai`), `L2` (never expose internal AI URL), `L3` (UI treats SSE close without `done`/`error` as error), `L4` (`docker-compose.yml` fails fast on missing `${HEMOU_*}`), `L5` (Ollama memory env vars in `.env`), `L6` (connection string from user-secrets/env vars only; fail fast if missing), `L7` (README quick start + `crypto.randomUUID` HTTPS/localhost note).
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
| Packages (Infrastructure only) | `Npgsql`, `Pgvector`, `Dapper`, `DbUp` (PostgreSQL), `UglyToad.PdfPig`, `Markdig`, S3 client (for optional MinIO provider), `Testcontainers.PostgreSql` (test project only) |
| Test data | Minimal local fixtures (sample `.md`, `.txt`, digital `.pdf`, and an unknown binary extension) in test projects; full synthetic corpus generator is M2 |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits. All `.cs` files obey PRD section 11 (one type per file, `Hemou.Core` free of vendor SDKs, validated options with `ValidateOnStart`, new `private static` methods after public methods).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Phase 0 carry-over fixes (L1–L6) & solution test projects | `src/Hemou.Api/`, `src/Hemou.Infrastructure/Ai/`, `web/src/app/core/chat/`, `docker-compose.yml`, `.env.example`, `tests/` | `DatabaseOptions` (validated connection string from user-secrets/env only); health check embedding non-empty guard; redaction of internal AI URL; Angular SSE premature-EOF error handling; test projects `Hemou.Core.Tests`, `Hemou.Infrastructure.Tests`, `Hemou.Api.Tests` | `ConnectionStrings:HemouDb` (env/user-secrets only), `OLLAMA_MAX_LOADED_MODELS`, `OLLAMA_NUM_PARALLEL`, `OLLAMA_KEEP_ALIVE`, `OLLAMA_FLASH_ATTENTION`, `OLLAMA_KV_CACHE_TYPE` | Unit/API tests for L1, L2, L6; Angular unit test for L3 | **Flag (>5 files)** — spans carry-over fixes + test project scaffolding |
| **C2** | Persistence foundation & DbUp schema migrations | `src/Hemou.Infrastructure/Persistence/`, `src/Hemou.Api/` | `DbMigrationRunner` (runs embedded DbUp SQL scripts at startup), `IDbConnectionFactory`, `NpgsqlConnectionFactory`; tables: `blobs` (SHA-256 key, size, mime, ref count), `documents` (level, status, `document_type` default `Generic`, `metadata` JSONB + GIN index, parser/extractor versions, warnings, ACL, content hash, embedding model, profile), `chunks` (content, locator JSONB, `vector(1024)` without HNSW, ACL, profile), `ingestion_jobs` (queue state, progress counters, timestamps, error message) | `Hemou:Persistence:RunMigrationsOnStartup` | Testcontainers integration test: migrations apply cleanly, idempotent re-run, GIN index present, no HNSW index yet | **Flag (>5 files / >200 lines)** |
| **C3** | Content-addressed blob store (local FS + optional MinIO) | `src/Hemou.Core/Knowledge/`, `src/Hemou.Infrastructure/Knowledge/Storage/` | `IBlobStore` (put-by-stream returning SHA-256 + size, open-read, exists, delete), `BlobDescriptor`, `BlobStoreOptions`, `LocalFileSystemBlobStore`, `S3BlobStore` (MinIO/S3-compatible), `BlobGarbageCollector` (deletes unreferenced blobs) | `Hemou:BlobStore:Provider`, `Hemou:BlobStore:LocalRootPath`, `Hemou:BlobStore:S3:*` | Unit tests for SHA-256 deduplication, path-traversal guard, GC ref-count safety; Testcontainers/integration test for local FS provider | **Flag (>5 files)** |
| **C4** | Open file-type model: format registry, magic-byte sniffer & safety limits | `src/Hemou.Core/Knowledge/Formats/`, `src/Hemou.Infrastructure/Knowledge/Formats/` | `FormatRegistryOptions`, `FormatRule` (id, extensions, mime types, magic signatures, parser name, enabled, max bytes, max pages, denied flag), `IContentSniffer`, `MagicByteContentSniffer`, `SniffResult` (detected mime, extension mismatch warning), `IFormatRegistry`, `ConfiguredFormatRegistry` | `Hemou:Formats:DeniedExtensions`, `Hemou:Formats:DeniedMimeTypes`, `Hemou:Formats:DefaultMaxBytes`, `Hemou:Formats:ParseTimeoutSeconds`, `Hemou:Formats:Rules` | Unit tests: magic-byte detection vs spoofed extension warning, denied executable stored at L0 only or rejected, disabled format → `Unsupported` (L0) | **Flag (>5 files)** |
| **C5** | Pure parser plugin contract & M1 parsers (PDF, Markdown, plain text) + M2 hooks | `src/Hemou.Core/Knowledge/Parsing/`, `src/Hemou.Infrastructure/Knowledge/Parsing/` | `IDocumentParser` (supported formats, version, pure parse with timeout/cancellation), `ParsedDocument` (blocks, attributes, warnings, in-memory `PageLayout` with page size, rotation, word bounding boxes), `ParsedBlock` (kind including `Heading`, `Paragraph`, `Table`, `List`, `Header`, `Footer`, locator), `BlockLocator`, `PageLayout`, `WordBoundingBox`, `TextSanitizer` (control chars, Unicode NFC, whitespace), `PdfPigDocumentParser` (detects repeated headers/footers as `Header`/`Footer` blocks), `MarkdigDocumentParser`, `PlainTextDocumentParser` | `Hemou:Parsing:HeaderFooterRepeatThreshold` | Unit tests: PDF repeated headers/footers separated from body, page layout & word bboxes populated in memory, Markdown section hierarchy, plain text sanitization, parser timeout enforcement | **Flag (>5 files / >200 lines)** |
| **C6** | Structure-aware chunking, M2 classifier/chunker registry seams & batched embeddings | `src/Hemou.Core/Knowledge/Chunking/`, `src/Hemou.Core/Knowledge/Classification/`, `src/Hemou.Infrastructure/Knowledge/` | `IDocumentClassifier` (default `GenericDocumentClassifier` always returns `Generic`), `IDocumentChunker`, `IChunkerRegistry` (dispatches by `document_type`, falls back to `Generic`), `StructureAwareChunker` (target 400, max 512, overlap 50 tokens within section only; excludes `Header`/`Footer` blocks; builds embedding text = title + section path + content), `TokenEstimator`, `BatchEmbeddingService` (batches calls, validates vector dimension == 1024) | `Hemou:Chunking:TargetTokens`, `Hemou:Chunking:MaxTokens`, `Hemou:Chunking:OverlapTokens`, `Hemou:Embeddings:BatchSize`, `Hemou:Embeddings:ExpectedDimensions` | Unit tests: token budget, intra-section-only overlap, header/footer exclusion, dimension mismatch fails cleanly, default classifier returns `Generic` | **Flag (>5 files)** |
| **C7** | Local-folder connector, durable Postgres job queue & incremental ingestion worker | `src/Hemou.Core/Knowledge/Ingestion/`, `src/Hemou.Infrastructure/Knowledge/Ingestion/` | `IngestionOptions` (sources with required non-empty `AllowedPrincipals`, include/exclude globs, `EnableAdminEndpoints`), `SourceConfig`, `LocalFolderConnector` (implements `IKnowledgeSourceConnector`), `IIngestionJobRepository`, `IngestionJob`, `IngestionJobStatus`, `DocumentStatus`, `ProcessingLevel`, `IngestionWakeupChannel` (in-memory wake-up signal only), `IngestionWorker` (`BackgroundService` claiming jobs via `FOR UPDATE SKIP LOCKED`, crash recovery, incremental skip on hash+model+profile, ACL-only update without re-embedding, atomic re-index, deletion reconciliation, blob-store re-processing, outdated parser version flagging) | `Hemou:Ingestion:EnableAdminEndpoints`, `Hemou:Ingestion:WorkerPollIntervalSeconds`, `Hemou:Ingestion:MaxConcurrency`, `Hemou:Ingestion:Sources` | Testcontainers integration tests: SKIP LOCKED claim, crash resume, unchanged file → 0 embedding calls, ACL-only change → 0 embedding calls, modified file atomic swap, deleted file reconciliation, re-process from blob store without source re-fetch, metadata never mutates ACL | **Flag (>5 files / >200 lines)** |
| **C8** | Ingestion admin endpoints, document library API, download & full system health | `src/Hemou.Api/Endpoints/`, `src/Hemou.Api/Configuration/` | Endpoints: `POST /api/ingestion/jobs`, `GET /api/ingestion/jobs`, `GET /api/ingestion/jobs/{id}`, `POST /api/knowledge/documents/reprocess` (all gated by `Hemou:Ingestion:EnableAdminEndpoints`), `GET /api/knowledge/documents` (paged, sortable, filterable by source/status/level/search), `GET /api/knowledge/documents/{id}`, `GET /api/knowledge/documents/{id}/download` (streamed through API with ACL check seam), `GET /api/health` (DB, pgvector, AI, blob store, workers, queue depth) | Uses `Hemou:Ingestion:EnableAdminEndpoints` | API integration tests: admin endpoints return 404/403 when disabled, download streams from blob store with ACL check, health reports degraded components without leaking internal URLs | **Flag (>5 files)** |
| **C9** | Read-only Angular document library & job status view | `web/src/app/features/library/`, `web/src/app/core/knowledge/` | `DocumentLibraryService`, `DocumentSummary`, `DocumentDetail`, `DocumentLibraryComponent` (browse, filter by source/status/level, search by name, pagination, sort, download trigger), navigation shell linking Chat and Document Library | `web/src/environments/*` | Angular unit tests for `DocumentLibraryService` and `DocumentLibraryComponent` | **Flag (>5 files)** |
| **C10** | Portfolio docs, repo governance & security hygiene (`PG-1`, `PG-2`, `PG-6`, `PG-7`, `L7`) | `README.md`, `docs/`, `.github/` | `README.md` (pitch, badges, Mermaid architecture, <=3-command quick start, `crypto.randomUUID` note, roadmap, docs links), `docs/architecture.md`, `docs/configuration.md`, `docs/security.md`, initial ADRs (`docs/adr/0001-modular-monolith.md`, `0002-open-file-model-blob-store.md`, `0003-postgres-skip-locked-queue.md`), `.github/ISSUE_TEMPLATE/*`, `.github/pull_request_template.md`, `CONTRIBUTING.md`, `SECURITY.md`, `CODE_OF_CONDUCT.md`, `.github/dependabot.yml` | Documents all `Hemou:*` and `HEMOU_*` keys | Verify <=3-command quick start cleanly from fresh checkout | **Flag (>5 files)** — documentation/governance files only |

---

## 4. Workflow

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

## 5. Acceptance criteria

| AC ID | Given / When / Then | PRD IDs | Verification |
| :--- | :--- | :--- | :--- |
| **AC-M1-1** | **Given** Phase 0 carry-over fixes are applied, **When** Ollama returns an empty embedding vector on `GET /api/health/ai` or `ConnectionStrings:HemouDb` is missing at startup or a `${HEMOU_*}` Compose variable is unset, **Then** `/api/health/ai` returns 503 without exposing internal URLs, API startup fails fast, Compose fails fast, and the Angular client reports an error when an SSE stream closes without `done`/`error`. | `FR-ADM-3`, `NFR-SEC-3` (L1–L6) | Unit, API, Angular unit, manual |
| **AC-M1-2** | **Given** two files with identical byte content in different folders, **When** both are ingested, **Then** the blob store writes the content once under its SHA-256 hash, increments reference tracking, and deletes the blob only after all referencing documents are removed. | `BS-1`, `BS-2`, `BS-3` | Unit, integration (Testcontainers) |
| **AC-M1-3** | **Given** a file whose extension is `.pdf` but whose magic bytes are a ZIP or executable, **When** ingested, **Then** content sniffing detects the true MIME type, logs a mismatch warning, and denied/unknown/disabled types are stored at L0 with status `Unsupported` and never executed. | `FT-1`, `FT-2`, `FT-3`, `FT-8` | Unit, integration (Testcontainers) |
| **AC-M1-4** | **Given** a digital PDF with repeated headers/footers, a Markdown file with nested headings, and a plain text file with control characters, **When** parsed and chunked, **Then** parsers run purely within timeout/memory limits, repeated PDF headers/footers are emitted as `Header`/`Footer` blocks excluded from body chunks, `PageLayout` with word bounding boxes is populated in memory, text is sanitized, chunks respect 400 target / 512 max / 50 intra-section overlap, and embedding text includes title + section path + content. | `FT-5`, `FT-6`, `FR-ING-6`, `FR-ING-7` | Unit |
| **AC-M1-5** | **Given** an already-indexed source, **When** ingestion runs again with (a) unchanged files, (b) ACL-only config changes, (c) a modified file, and (d) a deleted file, **Then** (a) triggers 0 embedding calls, (b) updates document and chunk ACLs with 0 embedding calls, (c) atomically replaces chunks, and (d) removes the deleted document and reconciles blob references. | `FR-ING-1`, `FR-ING-2`, `FR-ING-4`, `FR-ING-5` | Integration (Testcontainers) |
| **AC-M1-6** | **Given** multiple queued ingestion jobs and a simulated worker crash mid-job, **When** workers claim jobs with `FOR UPDATE SKIP LOCKED` and restart, **Then** no job is processed twice concurrently, stalled jobs resume cleanly, and progress counters remain accurate. | `FR-ING-3`, `FR-ADM-2` | Integration (Testcontainers) |
| **AC-M1-7** | **Given** documents already stored in the blob store (including L0 `Unsupported` files or files parsed with an older parser version), **When** an admin triggers re-processing after enabling a format or bumping parser version, **Then** affected documents are flagged outdated and re-processed from the blob store without re-fetching from the source. | `FT-4`, `FR-ADM-2` | Integration (Testcontainers), API |
| **AC-M1-8** | **Given** M2 hooks in M1, **When** documents are persisted, **Then** `documents.document_type` defaults to `Generic` via `IDocumentClassifier`, `documents.metadata` is JSONB with a GIN index, the chunker registry dispatches by document type falling back to `Generic`, no HNSW index exists yet, and metadata never modifies document or chunk ACLs. | `FR-ING-6`, `FR-ING-4` | Integration (Testcontainers), unit |
| **AC-M1-9** | **Given** `Hemou:Ingestion:EnableAdminEndpoints` is `false` (default), **When** a client calls ingestion job or re-process endpoints, **Then** the API refuses access; and **When** a client downloads a document via `GET /api/knowledge/documents/{id}/download`, **Then** bytes stream through the API after an ACL check and the blob store is never directly reachable. | `BS-4`, `FR-ADM-2`, `NFR-SEC-3` | API (security) |
| **AC-M1-10** | **Given** indexed and L0 documents exist, **When** a user opens the Angular Document Library, **Then** they can browse, search by name, filter by source/status/level, sort, paginate, inspect status/level/warnings, and download permitted files; and `GET /api/health` reports DB, pgvector, AI, blob store, workers, and queue depth. | `FR-LIB-1`, `FR-ADM-3`, `QA-1` | API, Angular unit, manual/demo |
| **AC-M1-11** | **Given** the repository root and `docs/` folder, **When** a developer follows `README.md`, **Then** the stack starts in 3 commands or fewer, `docs/` contains architecture, ADRs, security model, and `configuration.md`, governance files (`CONTRIBUTING.md`, `SECURITY.md`, `CODE_OF_CONDUCT.md`, templates, Dependabot) exist, and zero secrets exist in git history. | `PG-1`, `PG-2`, `PG-6`, `PG-7`, `NFR-SEC-3` (L7) | Manual / review |

---

## 6. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Trusting file extensions instead of magic bytes | Malicious or mislabeled files hit the wrong parser or bypass deny lists | Sniff magic bytes first (`FT-2`); record mismatch warning; enforce denied list |
| Leaving `AllowedPrincipals` optional on sources | Accidental world-readable documents | Require non-empty `AllowedPrincipals` at config validation (`ValidateOnStart`); deny by default |
| Exposing admin ingestion endpoints unconditionally before M4 auth | Any unauthenticated caller can trigger re-indexing or DoS | Gate behind `Hemou:Ingestion:EnableAdminEndpoints` (default `false`) until M4 RBAC |
| Using `Channel<T>` as the durable job queue | Jobs lost on restart or crash | Persist jobs in Postgres with `FOR UPDATE SKIP LOCKED`; use `Channel` only as a wake-up nudge |
| Storing raw bytes in Postgres or serving blob paths directly | Database bloat and path-traversal / ACL bypass | Content-addressed blob store (`BS-1`); stream downloads only via API with ACL check (`BS-4`) |
| Logging extracted document text or connection strings | Sensitive enterprise data or credentials leak into logs | Enforce PRD rule 5: log IDs, counts, hashes, and safe error codes only |
| Creating HNSW index in M1 | Premature index maintenance overhead before retrieval tuning | Explicitly defer HNSW index to M3 |

---

## 7. Demo script and portfolio artifacts

- **Demo script:**
  1. Start stack in ≤3 commands from `README.md` (`docker compose up -d`, pull models, start API/UI).
  2. Call `GET /api/health` → show healthy DB, pgvector, AI, blob store, workers, and queue depth.
  3. Point a configured local folder source at sample PDF, Markdown, plain text, and an unsupported file (e.g., `.bin`); trigger ingestion job.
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

## 8. Risks and open questions

- **RAM pressure during batch embedding:** On ~4.8 GB Docker RAM (CPU-only), keeping both `llama3.2:3b` and `qwen3-embedding:0.6b` loaded may still spike memory during large PDF batches. Mitigate via `L5` Ollama env vars and small configurable embedding batch sizes.
- **Repeated header/footer heuristic on short PDFs:** A 1–2 page PDF has too few pages to detect repeated headers/footers statistically. *Open question:* Should header/footer repetition detection require ≥3 pages by default (configurable)?
- **Token counting without heavy tokenizer SDKs:** Estimating tokens for 400/512/50 budgets without coupling `Hemou.Core` to a specific model tokenizer may drift slightly from `qwen3-embedding:0.6b` tokenization. Keep `TokenEstimator` behind an interface in `Hemou.Core` with conservative char/word ratios.
- **Upload endpoint timing:** PRD `FR-ING-2` notes upload is for admin/authorized users after M4; M1 includes only the local-folder connector and defers upload UI/API to M4 (`FR-LIB-3`).

---

## 9. Effort estimate

- **Estimated effort:** 24–32 hours (~3–4 weeks at 6–10 hours/week).
- **Expected file count:** ~45–55 production files (backend `.cs`, SQL migrations, Angular components/services, docs/templates) and ~18–25 test files.

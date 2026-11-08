# Changelog

All notable changes to Hemou are documented in this file.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.2.0] - Milestone M1: Ingestion Core and Open File Model

### Added
- DDD + Clean Architecture solution split: `Hemou.SharedKernel`, `Hemou.Domain`, `Hemou.Application`, `Hemou.Infrastructure`, `Hemou.Api`, and automated `Hemou.Architecture.Tests`.
- Source-generated `Mediator` pipeline with logging, command validation, and transactional `IUnitOfWork` behaviors.
- PostgreSQL persistence foundation: `DbUp` embedded migrations (`0001_initial_schema.sql`), `HemouWriteDbContext` (EF Core), `EfCoreUnitOfWork` + shared `IDbSession` (Decision X1), and `Dapper` read handlers.
- Content-addressed SHA-256 blob store (`LocalFileSystemBlobStore` and S3-compatible `S3BlobStore`), `StoredBlob` aggregate, and `BlobGarbageCollector`.
- Open file-type model: `MagicByteContentSniffer`, `ConfiguredFormatRegistry`, denylist, size/page/timeout guards.
- Pure document parsers: `PdfPigDocumentParser` (repeated header/footer band detection, `NeedsOcr`, `PageLayout` word bounding boxes), `MarkdigDocumentParser`, `PlainTextDocumentParser`, and `TextSanitizer`.
- Structure-aware chunking (`StructureAwareChunker`), `BatchEmbeddingService`, and `PostgresRetrievalProjectionWriter` (`retrieval.chunks`).
- `Document` and `IngestionJob` aggregates, `LocalFolderConnector`, `IngestionWorker` (`FOR UPDATE SKIP LOCKED` + crash recovery), and synthetic `samples/knowledge/` corpus.
- Development-gated ingestion/library/download APIs (`/api/ingestion/*`, `/api/knowledge/documents/*`) with deny-by-default ACL filtering and aggregated `GET /api/health`.
- Angular read-only Document Library (`/library`) and Ingestion Jobs (`/jobs`) views.
- Full-stack Docker Compose (`api`, `web`, `postgres`, `ollama`, optional `seaweedfs` profile), GitHub Actions CI, Dependabot, ADRs `0001`–`0005`, and governance docs.

### Fixed
- **L1:** `GET /api/health/ai` returns HTTP 503 ProblemDetails when the provider returns zero embeddings or an empty vector.
- **L2:** Removed internal AI endpoint URLs from all client responses and ProblemDetails.
- **L3:** Angular `ChatStreamService` and `ChatComponent` surface an error state when an SSE stream closes at EOF without a terminal `done` or `error` event.
- **L4:** `docker-compose.yml` fails fast on missing `HEMOU_*` and `OLLAMA_*` variables.
- **L5:** Added Ollama CPU memory tuning environment variables in `.env.example`.
- **L6:** Removed committed `ConnectionStrings:Hemou` default; enforced `ValidateOnStart()`.
- **L7:** Added `README.md` 3-command quick start and `crypto.randomUUID()` secure-context note.

## [0.1.0] - Milestone M0: Foundation

> **Release follow-up:** Tag `v0.1.0` at commit `00c4601` and publish the initial GitHub Release on origin.

### Added
- Initial .NET 10 Minimal API (`POST /api/chat/stream` SSE, `GET /api/health/ai`), Ollama integration via `Microsoft.Extensions.AI`, Angular 21 chat shell, and baseline Docker Compose (`postgres`, `ollama`).

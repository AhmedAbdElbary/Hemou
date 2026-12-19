# Changelog

All notable changes to Hemou are documented in this file.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased] - Milestone M10: Service Dependency Graph and GraphRAG (Track B, v0.11.0)

### Added
- Service graph in `software_knowledge` (`service_nodes`, `node_assertions`, `graph_edges`, `graph_slices`; migrations `0018`/`0019`) with exact canonical node keys, configured service aliases, repository-owned assertions, `declared`/`inferred`/`unresolved` provenance, confidence, and commit-pinned evidence.
- `RepositoryGraphSlice` rebuilt after every repository sync (including ACL-only) from AsyncAPI, OpenAPI/HTTP client, gRPC, and manifest/DB extractors, written under a per-repository advisory lock with monotonic `acl_version` and deletion tombstones.
- `IServiceGraphReadService`: bounded recursive-CTE traversal (upstream/downstream/both) with per-hop ACL, cycle guard, depth/node/edge/timeout caps, explicit truncation reasons, and commit-pinned edge evidence (`stale` when the snapshot is gone).
- Graph APIs `GET /api/graph/limits`, `GET /api/graph/nodes`, `GET /api/graph/nodes/{id}/impact`, and `GET /api/graph/edges/{id}/evidence` (`RequireReader`, `404` for invisible items).
- GraphRAG: `ImpactIntent` routing, single-seed `IGraphRagExpander` with hybrid fallback for ambiguous seeds, rank-only RRF fusion of graph evidence, "potentially affected services" chat framing, and `graphSeedNodeId` on citations.
- Lazy-loaded Angular **Impact Explorer** (`/impact`, Cytoscape.js) with provenance badges, truncation banner, and evidence drawer.
- `OrderPlaced` sample event flow (order, billing, notification), 6 US-7 golden-dataset questions (`eval/golden-dataset.json` 1.2.0), and ADR `0014-postgres-service-graph-and-graphrag.md`.
## [Unreleased] - Milestone M9: API Contracts and Query Router (Track B, v0.10.0)

### Added
- `ApiContract` aggregate (OpenAPI 3.0/3.1, AsyncAPI 2.x/3.x, Protobuf) with pinned permissive parsers, content-based contract detection, and an immutable-snapshot `$ref`/import sandbox (no network, absolute/UNC paths, or symlink escapes; bounded size/depth/time).
- Effective auth resolution (root inheritance, operation overrides, OR alternatives, AND combinations, scopes) that keeps `unknown` (nothing declared) distinct from `anonymous` (explicit `security: []`).
- Retrieval `api_specs` index profile (`simple` FTS, one chunk per operation) fed by outbox events `ApiContractIndexedV1`, `ApiContractRemovedV1`, and `ApiContractAclChangedV1`.
- `RuleAndLlmQueryRouter`: deterministic-first routing across `docs`, `code`, and `api_specs` (LLM classification off by default), per-profile ACL-pre-filtered hybrid branches, and rank-only cross-profile RRF. Chat accepts `scopes` (`auto`, `docs`, `code`, `api_specs`); citations carry `indexProfile` and an optional `api` locator.
- Contract APIs `GET /api/contracts` and `GET /api/contracts/{id}`, and a lazy-loaded Angular **API Contracts** page (`/contracts`) with kind/path filters, operations grouped by kind, a collapsible schema viewer, security schemes, and effective-auth rendering.
- Chat scope selector (`Auto (Router)` / `Docs` / `Code` / `API Specs`) replacing the M8 mode toggle, profile badges on citations, and API citations linking to contract details.
- Sample contracts (`order-api.yaml`, `inventory-api.yaml`, `order-events.yaml`, `billing.proto`), 18 Track B golden-dataset questions (`eval/golden-dataset.json` 1.1.0), and ADR `0013-api-contract-indexing-and-query-routing.md`.

## [Unreleased] - Milestone M8: Code Knowledge (Track B, v0.9.0)

### Added
- `SoftwareKnowledge` bounded context (`software_knowledge.*` schema) with `Repository` and `CodeUnit` aggregates, hardened bounded `git` CLI connector, incremental SHA sync, and ACL-only propagation with zero re-embedding calls.
- Syntax-only AST parsing via `Microsoft.CodeAnalysis.CSharp` (Roslyn) for C# and `TreeSitter.DotNet` 1.3.0 for TypeScript, JavaScript, Python, and Go.
- Retrieval `code` index profile with `simple` FTS, trigram symbol indexing, per-profile embedding dimension isolation, and outbox integration events (`CodeUnitIndexedV1`, `CodeUnitRemovedV1`, `RepositoryAclChangedV1`).
- Code Explorer APIs (`/api/code/repositories`, `/api/code/repositories/{name}/sync`, `/api/code/symbols`, `/api/code/snapshots/{repo}/{commit}/{*path}`) backed by offline immutable commit snapshots.
- Lazy-loaded Angular Code Explorer (`/code` and `/code/:repo/:commit/**path`), `CodeCitationsComponent` (`repo/path:Lx-Ly@commit`), and explicit `Docs` / `Code` mode toggle in chat.
- Synthetic multi-service sample repositories (`samples/repos/order-service`, `billing-service`, `notification-worker`), `init-sample-repos.ps1`, and ADR `0012-track-b-software-knowledge-and-ast-indexing.md`.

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

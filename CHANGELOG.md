# Changelog

All notable changes to Hemou are documented in this file.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased] - Milestone M12: External AI Ingestion Services & API-Key Providers (v1.1.0)

### Added
- Migration `0021_external_ai_ingestion_providers.sql`: capability flags (`supports_embeddings`, `supports_extraction`, `supports_ocr`), auth scheme/header, `is_external`, `embedding_dimensions`, rate/token caps, and `secret_ref` format CHECK on `admin_ai_providers`; `allow_external_ai_egress`, `data_classification`, and `pii_redaction_before_external` on `admin_sources`; per-stage provider FKs (`embedding_provider_id`, `extraction_provider_id`, `ocr_provider_id`) on `admin_index_profiles`.
- `ISecretResolver` (`SecretReferenceResolver`) supporting `env:NAME` and `file:NAME` references with `RedactedSecret` and fail-closed `SecretResolutionException`.
- `ExternalAiEgressPolicy` (D1–D4), `ExternalEndpointValidator`, and SSRF/DNS-rebinding-safe `"HemouExternalAi"` `HttpClient` (`ConnectCallback` IP re-validation, `AllowAutoRedirect = false`, `MaxResponseBytes`).
- `IngestionAiProviderRouter` per index profile and ingestion stage (`Embedding`, `Extraction`, `Ocr`) with `OpenAICompatible`, `ExternalHttpOcrService`, Polly v8 per-provider resilience, optional PII pre-redaction, and `ExternalAiIngestionAuditedV1` outbox events.
- Admin APIs (`RequireAdmin`): `POST /api/admin/ai-providers/{id}/test-connection`, `PUT /api/admin/index-profiles/{name}/providers`, and `PUT /api/admin/sources/{name}/external-egress`.
- Lazy-loaded Angular Admin UI extensions: capability badges, auth scheme & reference-only `secretRef` validation, Test Connection button, per-stage profile provider selectors with re-index warning, and source classification/egress controls.
- ADR `0016-external-ai-ingestion-providers-and-egress-policy.md` and updated configuration, security, domain-model, and assumptions documentation.

## [Unreleased] - Milestone M11: Production Readiness and Final Portfolio Sign-Off (v1.0.0)

### Added
- Production and local Compose parity with identical digest-pinned, non-root, read-only-root-FS images, explicit writable mounts, `cap_drop: ALL`, and memory limits.
- Caddy (Apache-2.0) reverse proxy terminating TLS 1.2/1.3 with HSTS and HTTP → HTTPS redirect.
- `ProductionConfigStartupValidator`: fails fast outside Development on dev auth gates, wildcard CORS, insecure OIDC metadata, missing DB TLS, or default secrets. Local Compose may use HTTP OIDC metadata only with `Mode=Local` plus `Hemou:Deployment:AllowInsecureOidcMetadataInLocalMode=true`.
- `DatabasePreflightChecker` (pgvector, PostgreSQL major version, TLS, non-superuser role) and a DbUp pre-migration backup gate.
- Permissive observability stack (OTel Collector, Prometheus, Alertmanager, Pushgateway, Aspire Dashboard; no Grafana bundled) with SLO, error-budget burn-rate, outbox/ingestion, TLS-expiry, and stale-backup alert rules, plus promtool/amtool tests.
- Backup, restore-verify, PITR-verify, off-host blob sync, VM re-provisioning, and chaos container-kill scripts (`scripts/ops/`) with runbooks for deploy, rollback, backup/restore, DR drill, secret rotation, TLS certificates, model swap, and observability.
- Apache JMeter (Apache-2.0) load plans (`search`, `chat-ttft`, `ingestion`, `mixed-500-users`) and measured local results in `docs/capacity-and-sizing.md`.
- GDPR data subject requests (`COMP-1`): `DataSubjectRequest` aggregate (migration `0020`), export and delete commands, self-only or audited-Admin access, `UserDataDeletionRequestedV1` consumers across Conversation, Workflow, Knowledge/Retrieval (PII metadata and search projection redaction) and Audit (`AuditPayloadTombstonedV1`, chain stays valid). Original blobs are retained per policy. Lazy-loaded **Privacy** page (`/privacy`).
- Admin-only, audited ISO 27001 / SOC 2 access review report (`GET /api/admin/access-review`) and compliance pack (`docs/compliance/`).
- ADR `0015-production-readiness-and-compliance.md`, ADR index, evaluation report, `v1.0.0` sign-off checklist, and README screenshots.

### Fixed
- Web image nginx base digest was truncated.
- Caddy rejected TLS clients that send no SNI (Java/JMeter against `localhost`); `default_sni` added.
- `backup-local.ps1` corrupted the dump on Windows PowerShell 5.1; the dump is now written inside the container and copied out.
- Chaos scripts used `docker kill`, which suppresses `restart: unless-stopped`; they now SIGKILL the container's host PID.
- Load test runners now set a writable report temp directory, can join a Docker network, and ship the `sample.txt` fixture `ingestion.jmx` expects.
- Production-environment API test fixtures (M9 contracts, M10 graph) now require HTTPS OIDC metadata.
- Deep audit DSR-1: DSR delete and export matched only raw `<sub>`, while ACLs, workflows and audit entries store `user:<sub>`. All DSR consumers and the export now match both forms (`DataSubjectPrincipals`), so direct ACL grants are removed (or replaced with a deny-all pseudonym), workflows are pseudonymized and included in exports, and audit payloads are tombstoned.
- Deep audit DSR-2: the retrieval cache is invalidated after the Knowledge/Retrieval DSR redaction commits, so warmed queries cannot return pre-redaction content.
- Deep audit DSR-3: added `DsrRetentionWorker`, which purges finished DSR records older than `Hemou:Privacy:DsrRecordRetentionDays` (365).
- Deep audit OPS-1: production Compose enables `PreMigrationBackupRequired`; the startup validator rejects migrations-on-startup without the backup gate outside Development/Local.
- Deep audit OPS-2: the API image includes `git`, and a writable `hemou_code_knowledge_data` volume backs Track B workspaces under the read-only root filesystem.
- Deep audit OPS-3/4: backup scripts convert Npgsql connection strings to libpq `PG*` variables (also used by `prod-pitr-verify.sh`). Local backups resolve the project-prefixed blob volume and fail fast if it is missing. Restore-verify extracts and re-hashes blobs against a manifest. The PITR query uses `occurred_at`. The reprovision flow restores a Compose/config bootstrap bundle.
- Deep audit OPS-5: Caddy runs non-root on container ports 8080/8443 (host 80/443) without `NET_BIND_SERVICE`. README and demo scripts use the working `docker-compose.yml` + `docker-compose.local.yml` overlay. The contract-parser timeout test cancels deterministically.
- Load-test search scenario relabelled as document-catalog search, with M7 hybrid-retrieval latencies cited alongside it.

### Known limitations
- CPU TTFT and the ≥ 50 pages/min ingestion target could not be verified on the 1-vCPU benchmark VM; see `docs/capacity-and-sizing.md`.
- Approval SSE replay buffer and tool rate limiter remain single-instance (single-VM topology).
- Running evaluations inside the API container requires mounting `eval/` and `samples/`.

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

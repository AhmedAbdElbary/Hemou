# Hemou

> Self-hostable enterprise AI assistant for engineering knowledge — format-agnostic ingestion, grounded citations, safe human-approved actions, and full observability.

[![CI](https://github.com/AhmedAbdElbary/Hemou/actions/workflows/ci.yml/badge.svg)](https://github.com/AhmedAbdElbary/Hemou/actions/workflows/ci.yml)
[![License: Apache-2.0](https://img.shields.io/badge/License-Apache--2.0-blue.svg)](LICENSE.txt)
![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4)
![Angular 21](https://img.shields.io/badge/Angular-21-DD0031)

---

## Architecture

```mermaid
flowchart TB
    Web[Angular 21 SPA + Nginx<br/>Chat · Library · Jobs] -->|/api/*| Api[Hemou.Api<br/>Minimal APIs · SSE · Mediator]
    Api --> App[Hemou.Application<br/>Commands · Queries · Contracts]
    App --> Dom[Hemou.Domain + SharedKernel<br/>Pure Domain Models & Invariants]
    Api --> Infra[Hemou.Infrastructure<br/>EF Core Write · Dapper Read · DbUp<br/>Parsers · Chunkers · Blob Store · AI]
    Infra --> PG[(PostgreSQL 17 + pgvector<br/>knowledge.* · retrieval.*)]
    Infra --> Ollama[Ollama<br/>llama3.2:3b · qwen3-embedding:0.6b]
    Infra --> Blobs[(Blob Store<br/>Local FS or S3 / SeaweedFS)]
```

---

## Quick Start (3 Commands)

> **Prerequisites:** .NET 10 SDK, Docker Engine / Docker Desktop with ~4.8 GB RAM allocated for CPU-only local models (plus `python3` if running `scripts/demo.sh`).

```bash
cp .env.example .env
docker compose -f docker-compose.yml -f docker-compose.local.yml up -d --build
docker exec hemou-ollama sh -c "ollama pull llama3.2:3b && ollama pull qwen3-embedding:0.6b"
```

Open `http://localhost:4200` in your browser (or `https://localhost:8443` through the Caddy TLS proxy). The base `docker-compose.yml` is not runnable on its own: always combine it with `docker-compose.local.yml` (local/offline) or `docker-compose.prod.yml` (production, see [deployment runbook](docs/runbooks/)).

### One-Command Demo Mode (M4, Keycloak + Mock Internal API + Synthetic Corpus)

```powershell
./scripts/demo.ps1
```

Or on Linux/macOS:

```bash
./scripts/demo.sh
```

This starts PostgreSQL, Ollama, Keycloak (imported `hemou` realm), `Hemou.MockInternalApi`, `Hemou.Api`, and `web`, generates and ingests the synthetic demo corpus, and prints the demo user accounts (`reader`, `engineer`, `doccontrol`, `approver`, `admin`, `restricted-reader`, `engineering-lead` — password `HemouDemo!2026`).

> **Browser note:** The Angular chat client uses `crypto.randomUUID()`, which browsers restrict to secure contexts (`https://` or `http://localhost`). Access the UI via `http://localhost:4200` (not `0.0.0.0` or a plain HTTP LAN IP).

---

## Screenshots

Captured from the running `v1.0.0` stack behind the Caddy TLS proxy (synthetic demo data).

| Document Library | Privacy & Data Subject Requests |
| :---: | :---: |
| ![Document library](docs/screenshots/library.png) | ![Privacy and DSR panel](docs/screenshots/privacy.png) |
| **Audit Log** | **Ingestion Jobs** |
| ![Audit log](docs/screenshots/audit.png) | ![Ingestion jobs](docs/screenshots/jobs.png) |

More: [chat](docs/screenshots/chat.png), [admin](docs/screenshots/admin.png), [impact explorer](docs/screenshots/impact.png), [API contracts](docs/screenshots/contracts.png), [evaluation](docs/screenshots/evaluation.png).

---

## Features (M0–M11)

`v1.0.0` completes both tracks: **Track A** (engineering documents: ingestion, document intelligence, cited answers, approvals, audit) and **Track B** (software knowledge: code, API contracts, service graph).

- **Production Readiness & Compliance (M11, `v1.0.0`):**
  - Identical digest-pinned, non-root, read-only-root-FS images for local and production Compose; Caddy reverse proxy with TLS 1.2/1.3 and HSTS ([ADR 0015](docs/adr/0015-production-readiness-and-compliance.md)).
  - `ProductionConfigStartupValidator` fails fast outside Development on dev auth gates, wildcard CORS, missing DB TLS, or default secrets; `DatabasePreflightChecker` (pgvector, PostgreSQL version, TLS, non-superuser) and a DbUp pre-migration backup gate.
  - Permissive observability stack (OTel Collector, Prometheus, Alertmanager, Aspire Dashboard; no Grafana bundled) with SLO and error-budget alert rules.
  - Backup/restore, DR and chaos scripts under `scripts/ops/` with [runbooks](docs/runbooks/); Apache JMeter load plans with measured results in [capacity-and-sizing.md](docs/capacity-and-sizing.md).
  - GDPR data subject requests: `POST/GET /api/privacy/data-subject-requests` and `GET /api/privacy/data-subject-requests/{id}/export`. Delete removes or pseudonymizes the subject's data, redacts PII-tagged metadata in search, retains original blobs per policy, and tombstones audit payloads while the hash chain stays valid. Lazy-loaded **Privacy** page (`/privacy`).
  - ISO 27001 / SOC 2 access review report (`GET /api/admin/access-review`, Admin-only, audited) and a [compliance pack](docs/compliance/README.md).

- **Service Dependency Graph & GraphRAG (M10, `v0.11.0`, US-7):**
  - Static extraction of services, HTTP/gRPC endpoints, AMQP/Kafka channels and events, schemas, and datastores from AsyncAPI/OpenAPI/Protobuf contracts, HTTP/gRPC client code, `docker-compose` manifests, and DB connection strings into a per-repository graph slice with `declared`/`inferred`/`unresolved` provenance, confidence, and commit-pinned evidence.
  - Bounded PostgreSQL recursive-CTE traversal (no graph extension) with per-hop ACL, cycle guard, depth/node/edge/timeout caps, and explicit truncation ([ADR 0014](docs/adr/0014-postgres-service-graph-and-graphrag.md)).
  - GraphRAG for impact questions ("What is the blast radius if the `OrderPlaced` event payload changes?"): single-seed expansion fused with hybrid search via rank-only RRF, framed as *potentially affected services within the indexed snapshot visible to you*.
  - Endpoints: `GET /api/graph/limits`, `GET /api/graph/nodes?q=`, `GET /api/graph/nodes/{id}/impact?direction=&depth=`, and `GET /api/graph/edges/{id}/evidence`.
  - Angular **Impact Explorer** (`/impact`, lazy-loaded Cytoscape.js) with provenance badges, truncation banner, and an evidence drawer; graph citations in chat link to it.
  - Sample event flow under `samples/repos/` (`order-service` publishes `OrderPlaced`; `billing-service` and `notification-worker` consume it).
- **API Contracts & Automatic Query Routing (M9, `v0.10.0`, US-7):**
  - OpenAPI 3.0/3.1, AsyncAPI 2.x/3.x, and Protobuf contracts parsed from synced repositories with pinned permissive parsers inside an immutable-snapshot `$ref`/import sandbox; effective auth keeps **Unknown (not declared)** distinct from **Anonymous (explicit)**.
  - New `api_specs` Retrieval profile and deterministic-first `IQueryRouter` (LLM classification off by default) fusing ACL-pre-filtered `docs`, `code`, and `api_specs` branches with rank-only RRF ([ADR 0013](docs/adr/0013-api-contract-indexing-and-query-routing.md)).
  - Endpoints: `GET /api/contracts` (paging, `kind`/`repositoryId`/`path` filters) and `GET /api/contracts/{id}`.
  - Angular **API Contracts** page (`/contracts`) with operations grouped by kind, schema viewer, security schemes, and effective auth; chat **scope selector** (`Auto (Router)` default, multi-select `Docs` / `Code` / `API Specs`) and profile badges on citations with links to contract details.
  - Sample contracts under `samples/repos/` (`order-service/contracts/*.yaml`, `billing-service/proto/billing.proto`).

- **Track B Code Knowledge, AST Indexing & Code Explorer (M8, `v0.9.0`, US-7):**
  - Separate `SoftwareKnowledge` bounded context (`software_knowledge.*` schema) with hardened bounded `git` CLI connector (hooks/filters/LFS/submodules/credential helpers disabled, bare repo `git cat-file --batch` blob reads, partial fetch quotas, credential redaction, and ACL-only sync with 0 re-embedding calls).
  - Syntax-only AST parsing via Roslyn (`C#`) and `TreeSitter.DotNet` (`TypeScript`, `JavaScript`, `Python`, `Go`), feeding the `code` Retrieval profile (`simple` FTS, trigram `fully_qualified_name` index, per-profile embedding dimensions).
  - Endpoints: `GET /api/code/repositories`, `POST /api/code/repositories/{name}/sync` (`Admin`), `GET /api/code/symbols`, `GET /api/code/snapshots/{repo}/{commit}/{*path}` (offline immutable commit snapshots).
  - Angular **Code Explorer** (`/code` and `/code/:repo/:commit/**path?L=start-end`) with repository sidebar, symbol search/filters, line-numbered highlighted snapshot preview, and explicit `Docs` / `Code` mode toggle in chat with `repo/path:Lx-Ly@commit` citations.
  - Synthetic multi-service sample repositories under `samples/repos/` (`order-service`, `billing-service`, `notification-worker`) with `samples/repos/init-sample-repos.ps1`.
- **Multi-Format Isolated Parsing, Safe ZIP & Optional OCR (M7, `v0.8.0`):**
  - Out-of-process `Hemou.ParseWorker` with CPU/memory/timeout/temp-storage limits, zero network resolution, and cumulative compressed-Office XML budgets for `.docx`, `.xlsx`, `.pptx` (`DocumentFormat.OpenXml` MIT), `.csv`/`.tsv` (`CsvHelper`), `.json`/`.yaml`/`.xml`, `.html` (`AngleSharp` MIT), `.eml` (`MimeKit` MIT), and safe ZIP archives (`ZipArchiveHandler` with bomb & `../` path-traversal guards and inherited parent ACLs).
  - Optional isolated Tesseract OCR worker (`--profile ocr`, disabled by default, concurrency 1) for scanned PDFs (`NeedsOcr`) and images (`.png`, `.jpg`, `.tiff`).
- **Admin UI, OWASP ASVS L2 Hardening & Provider Portability (M7, `v0.8.0`, `US-6`):**
  - Lazy-loaded Angular Admin UI (`/admin`, `Admin`-guarded) for sources, jobs/dead-letter retry, formats, document types/field schemas, templates, index profiles, AI providers/models (zero secret exposure), settings, and `US-6` reprocess triggers.
  - Security headers middleware, per-user/IP rate limiting (`429` + `Retry-After`), `IPromptGuardrail` direct/indirect injection protection, Polly v8 resilience with keyword-only retrieval fallback during embedding outages, ACL-aware bounded caching, and config-only provider swapping (`Ollama` / `AzureOpenAI` / `OpenAI` / `CopilotSdk` chat-only; LocalFS / SeaweedFS `--profile s3`).

### Optional Docker Compose Profiles (`s3`, `ocr`, `observability`)

```bash
# Enable Apache-2.0 SeaweedFS S3-compatible blob store
docker compose -f docker-compose.yml -f docker-compose.local.yml --profile s3 up -d

# Enable isolated concurrency-1 OCR worker (off by default for 4.8 GB RAM budget)
docker compose -f docker-compose.yml -f docker-compose.local.yml --profile ocr up -d
```

- **OIDC/JWT Auth, RBAC & Authorized Read Tools (M4):** Keycloak OIDC/PKCE (`angular-auth-oidc-client`), 5 realm roles (`Reader`, `Engineer`, `DocumentController`, `Approver`, `Admin`), persistent ACL overrides (`0008_document_acl_overrides.sql`), authenticated multipart upload (`POST /api/ingestion/uploads`) with magic-byte sniffing, `Hemou.MockInternalApi` enforcing JWT audience & scopes, read-only `Workflow` tools (`get_asset_details`, `list_work_orders`, `get_change_request`) using user-delegated token pass-through / RFC 8693 exchange, `tool_call` SSE events, and `Hemou.Security.Tests` (`QA-2`).
- **Workflows, Human Approval Gates & Real-Time Status (M5, `v0.6.0`, US-5):**
  - Multi-step `WorkflowRun` and `ApprovalRequest` state machines (`0009_workflows_and_approvals.sql`) with `WorkflowStartupRecoveryHostedService` and `ApprovalExpirySweepService`.
  - Write tools (`create_change_request`, `update_work_order`) gated behind human approval with before/after `ActionDiff`, configurable Separation of Duties, `If-Match` ETag preconditions, and durable single-transaction idempotency in `Hemou.MockInternalApi` (`Microsoft.Data.Sqlite`).
  - Chat `approval_required` SSE events, inline `ApprovalCardComponent`, `ApprovalsInboxComponent` (`/approvals`), `WorkflowStatusComponent` (`/workflows/:id`), and per-event authorized SSE stream (`GET /api/approvals/stream`).
  - **M5 Endpoints:** `GET /api/approvals`, `GET /api/approvals/{id}`, `POST /api/approvals/{id}/decision`, `POST /api/approvals/{id}/reauthorize`, `GET /api/approvals/stream`, `GET /api/workflows/{id}`.

- **Hybrid Search & Local ONNX Reranking (M3):** SQL ACL-pre-filtered pgvector partial HNSW iterative scan (with exact fallback) + Postgres FTS (`ix_retrieval_chunks_tsv_gin`), RRF fusion (`k=60`), and CPU-bounded `Microsoft.ML.OnnxRuntime` cross-encoder reranking with SHA-256 startup verification.
- **Parameterized Structured Queries & Cited Answers (M3):** Allow-listed `StructuredMetadataQuery` (`FR-RET-6`) with zero LLM SQL, `AbstentionPolicy`, 4096-token budget allocation, nonce-tagged untrusted-content delimiters, persisted conversations with ACL re-verification on history reads, and side-by-side PDF/Markdown/text source preview drawer.

- **Open File-Type Model:** Content-addressed SHA-256 blob store (local filesystem or S3-compatible SeaweedFS) with magic-byte sniffing, configurable denylists, and L0 storage for unsupported formats.
- **Pure Parsers & Guards:** PDF (`PdfPig` with header/footer band detection and `NeedsOcr` detection), Markdown (`Markdig` with hierarchical section paths), and plain text with Unicode/control-char sanitization, timeout, byte, and page limits.
- **Data-Driven Document Intelligence (M2):** Config-driven document types (`Drawing`, `TechnicalSpecification`, `Certificate`, `Generic`), cheapest-first classification (`ConfigRule` → `FeatureScore` → strict-JSON `LlmFallback`), and layered metadata extraction (`ZoneTemplate`, `SpecHeaderFooter`, `CertificateField`, `LabelPosition`, verbatim-grounded `LlmRegionFallback`) with normalized bounding boxes and PII tagging.
- **Type-Specific Chunking & Atomic Revision Grouping (M2):** `DrawingChunker` (drawing card + notes + BOM + revision table with exact locators), `SpecificationClauseChunker`, and `CertificateChunker`; PostgreSQL advisory-lock serialized `RevisionGroup` updates synced atomically with `retrieval.chunks` in one UoW (Decision X1).
- **Document Library, Detail & PDF.js Review Queue (M2):** Angular views for filtering by type, revision status, and metadata (US-4: `"Show all drawings for pump skid P-101"`), inspecting confidence badges, PII tags, revision history, and admin chunks, and resolving `NeedsReview` items with local `pdfjs-dist` bounding-box region highlighting.
- **Durable Ingestion Queue & Streaming Chat:** PostgreSQL `FOR UPDATE SKIP LOCKED` job queue, SSE streaming chat (`POST /api/chat/stream`), and aggregated health (`GET /api/health`, `GET /api/health/ai`).

### Synthetic Corpus & M2 Demo

```bash
dotnet run --project tools/Hemou.CorpusGenerator -- --CorpusGenerator:OutputPath samples/synthetic-corpus --CorpusGenerator:Seed 42
```

1. Ingest `samples/synthetic-corpus` via `POST /api/ingestion/jobs`.
2. Open `/library`, filter `Type = Drawing`, `Metadata Key = equipment_tag`, `Metadata Value = P-101` (US-4).
3. Open `1234-ME-DWG-001` detail to inspect confidence badges, PII tags, revision history (`Rev C` current), and admin chunks.
4. Open `/review` to inspect `NeedsReview` items with highlighted PDF regions and submit a versioned correction.

---

## Tech Stack

| Layer | Technology |
| :--- | :--- |
| Backend | .NET 10, ASP.NET Core Minimal APIs, `Mediator` (MIT source-generated), `Microsoft.Extensions.AI` |
| Persistence | PostgreSQL 17 + `pgvector`, `DbUp` (migrations), `EF Core` (write side), `Dapper` (read side) |
| Parsing & Storage | `UglyToad.PdfPig`, `Markdig`, Local FS / `AWSSDK.S3` (SeaweedFS Apache-2.0) |
| Frontend | Angular 21 (standalone components, signals), Nginx |
| Testing | xUnit, `WebApplicationFactory`, `Testcontainers.PostgreSql`, `NetArchTest.Rules`, Vitest |

---

## Roadmap

| Milestone | Scope | Release |
| :--- | :--- | :---: |
| M0 | Foundation (API, SSE chat, config, Docker, Angular shell) | `v0.1.0` |
| **M1** | **Ingestion core & open file model + DDD clean-architecture split** | **`v0.2.0`** |
| **M2** | **Document intelligence (classification, title block/certificate extraction, revisions, review queue)** | **`v0.3.0`** |
| M3 | Hybrid search (HNSW + FTS + RRF + reranker) and cited answers | `v0.4.0` |
| M4–M5 | Identity/Keycloak, workflows & human-in-the-loop approvals | `v0.5.0`–`v0.6.0` |
| **M6** | **Transactional outbox, hash-chained audit, OpenTelemetry, feedback & evaluation (`observability` Compose profile)** | **`v0.7.0`** |
| **M7** | **Multi-format isolated parsing, Admin UI (`US-6`), OWASP ASVS L2 hardening, resilience & provider portability** | **`v0.8.0`** |
| M8–M10 | Track B: code knowledge, API contracts and query routing, service graph and GraphRAG | `v0.9.0`–`v0.11.0` |
| **M11** | **Production readiness: TLS proxy, hardened images, observability, DR, load tests, GDPR DSR, compliance pack** | **`v1.0.0`** |

---

## Documentation

- [Product Requirements (PRD)](docs/PRD.md)
- [Domain Model & Bounded Contexts](docs/domain-model.md)
- [Architecture Overview](docs/architecture.md)
- [Configuration Reference](docs/configuration.md)
- [Security Model](docs/security.md)
- [Assumptions & Decisions](docs/assumptions-and-decisions.md)
- [Architecture Decision Records (ADRs)](docs/adr/README.md)
- [Evaluation Report](docs/evaluation-report.md)
- [Capacity & Sizing (load test results)](docs/capacity-and-sizing.md)
- [Operations Runbooks](docs/runbooks/) · [Compliance Pack](docs/compliance/README.md)
- [`v1.0.0` Sign-Off Checklist (PG-1–PG-8)](docs/v1.0.0-signoff.md)
- [Contributing](CONTRIBUTING.md) · [Security Policy](SECURITY.md) · [Code of Conduct](CODE_OF_CONDUCT.md)

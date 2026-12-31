# Hemou

> **Self-hostable enterprise AI assistant for engineering documents and software systems** — combining format-agnostic ingestion, ACL-enforced hybrid RAG, GraphRAG impact analysis, and human-approved agent workflows.
> Built with **.NET 10**, **Angular 21**, **PostgreSQL 17 + pgvector**, and **Ollama** using strict **DDD + Clean Architecture** and **100% permissive OSS licenses** (Apache-2.0 / MIT / BSD — zero AGPL/GPL/SSPL runtime dependencies).

[![CI](https://github.com/AhmedAbdElbary/Hemou/actions/workflows/ci.yml/badge.svg)](https://github.com/AhmedAbdElbary/Hemou/actions/workflows/ci.yml)
[![Release](https://img.shields.io/badge/Release-v1.1.2-2EA44F.svg)](https://github.com/AhmedAbdElbary/Hemou/releases/tag/v1.1.2)
[![License: Apache-2.0](https://img.shields.io/badge/License-Apache--2.0-blue.svg)](LICENSE.txt)
![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4)
![Angular 21](https://img.shields.io/badge/Angular-21-DD0031)
![PostgreSQL 17 + pgvector](https://img.shields.io/badge/PostgreSQL-17%20%2B%20pgvector-336791)

**[Architecture](#architecture)** · **[Screenshots](#screenshots)** · **[Key Capabilities](#key-capabilities)** · **[Engineering Trade-Offs (16 ADRs)](#key-engineering-trade-offs)** · **[Quick Start](#quick-start)** · **[Interactive Course](docs/course/index.html)** · **[Database ERD](docs/db/erd.md)**

---

## Engineering Proof at a Glance

| Dimension | Verified Evidence (`v1.1.2`) |
| :--- | :--- |
| **Architecture & DDD** | **17** solution projects ([`Hemou.slnx`](Hemou.slnx): 7 `src/`, 9 `tests/`, 1 `tools/`) with automated [`NetArchTest.Rules`](tests/Hemou.Architecture.Tests/) boundary enforcement; strict CQRS (EF Core write, Dapper read, source-generated `Mediator`); **25** DbUp migrations (`0001`–`0025`) across **9** PostgreSQL schemas; **16** [ADRs](docs/adr/README.md). |
| **Security & Compliance** | Keycloak OIDC/PKCE with runtime `/api/identity/oidc-config`, **5** RBAC roles, SQL deny-by-default ACLs, OBO user-delegated tool calling, OWASP ASVS L2 hardening, tamper-evident hash-chained audit log, GDPR DSR (`/privacy`), ISO 27001 / SOC 2 [compliance pack](docs/compliance/README.md), and strictly permissive OSS licensing. |
| **Automated Verification** | **1,113** passing .NET tests across 8 non-performance assemblies (plus [`Hemou.Performance.Tests`](tests/Hemou.Performance.Tests/) & **4** JMeter load plans), **120** Angular Vitest tests across **39** spec files, **11** Playwright E2E tests across **10** spec files, **76**-question [golden eval dataset](eval/golden-dataset.json) (`v1.2.0`) with deterministic CI `eval-smoke` gate, and 6-job [CI pipeline](.github/workflows/ci.yml) verified on `v1.1.1`. |
| **Data & Retrieval** | Open file-type model with SHA-256 content-addressed blobs (Local FS / SeaweedFS S3), isolated out-of-process `Hemou.ParseWorker` + optional Tesseract OCR, atomic Knowledge→Retrieval revision sync (Decision X1), SQL ACL-pre-filtered `pgvector` partial HNSW + Postgres FTS + RRF (`k=60`) + ONNX cross-encoder reranking with inline citations & abstention. |
| **Track B Software Intelligence** | Bounded hardened `git` sync, syntax-only Roslyn (`C#`) + `TreeSitter.DotNet` (`TS`/`JS`/`Python`/`Go`) AST indexing (`/code`), OpenAPI 3.0/3.1 + AsyncAPI 2.x/3.x + Protobuf contract parsing with deterministic-first query router (`/contracts`), and PostgreSQL recursive-CTE Service Dependency Graph & GraphRAG (`/impact`). |
| **Production & External AI Governance** | Non-root read-only containers (digest-pinned third-party base images), cap-free Caddy TLS 1.2/1.3, permissive OTel/Prometheus/Alertmanager/Aspire observability, DR/PITR/chaos [runbooks](docs/runbooks/), **M12** per-stage External AI ingestion (connect-time SSRF guard & always-on PII redactor), and **O1 A1** Runtime Role Split (`All`, `Api`, `Worker`) + Postgres `LISTEN/NOTIFY` backplane. |

---

## Screenshots

Captured from the Angular Pages demo using synthetic engineering and multi-service data. Hemou follows the device theme until you use **Night mode** in the app bar. The browser remembers your choice. On smaller screens, **Menu** opens navigation and **History** opens saved conversations.

| Cited Streaming Chat | GraphRAG Service Impact Explorer |
| :---: | :---: |
| ![Cited streaming chat](docs/screenshots/chat.png) | ![GraphRAG service impact explorer](docs/screenshots/impact.png) |
| **ACL-Filtered Document Library** | **Admin & External AI Governance** |
| ![Document library](docs/screenshots/library.png) | ![Admin and external AI governance](docs/screenshots/admin.png) |

<details>
<summary><strong>More UI Screens (6):</strong> API Contracts, Audit Log, Privacy & DSR, Evaluation Dashboard, Ingestion Jobs, Night Mode</summary>

| API Contracts | Tamper-Evident Audit Log |
| :---: | :---: |
| ![API contracts](docs/screenshots/contracts.png) | ![Audit log](docs/screenshots/audit.png) |
| **GDPR Privacy & DSR** | **Evaluation Dashboard** |
| ![Privacy and DSR panel](docs/screenshots/privacy.png) | ![Evaluation dashboard](docs/screenshots/evaluation.png) |
| **Ingestion Jobs & Dead-Letter Queue** | **Night Mode** |
| ![Ingestion jobs](docs/screenshots/jobs.png) | ![Cited chat in night mode](docs/screenshots/chat-night.png) |

</details>

---

## Architecture

```mermaid
flowchart TB
    Client["Browser / API Client"] -->|"HTTPS TLS 1.2/1.3"| Caddy["Caddy Reverse Proxy<br/>Non-root · Cap-free · HSTS"]
    Caddy -->|"/"| Web["Angular 21 SPA + Nginx<br/>Chat · Library · Code · Contracts · Impact · Admin"]
    Caddy -->|"/api/*"| Api["Hemou.Api (.NET 10)<br/>Minimal APIs · SSE · Mediator<br/>Runtime Role: All · Api · Worker"]

    Api -->|"OIDC/PKCE · /api/identity/oidc-config"| KC["Keycloak<br/>5 RBAC Roles · JWT"]
    Api -->|"OS-bounded subprocess (no network)"| Parse["Hemou.ParseWorker<br/>OpenXML · HTML · EML · ZIP"]
    Api -.->|"Optional --profile ocr"| Ocr["Tesseract OCR<br/>Concurrency-1 Worker"]
    Api -->|"OBO JWT · HITL Approvals"| Mock["Hemou.MockInternalApi<br/>Idempotent Write Target"]

    Api -->|"EF Core Write · Dapper Read · DbUp (25)"| PG[("PostgreSQL 17 + pgvector<br/>9 Schemas · SKIP LOCKED Queue<br/>Outbox · LISTEN/NOTIFY Backplane")]
    Api -->|"SHA-256 Content-Addressed"| Blobs[("Blob Store<br/>Local FS or SeaweedFS S3")]

    Api -->|"Default Local Chat & Embeddings"| Ollama["Ollama<br/>llama3.2:3b · qwen3-embedding:0.6b"]
    Api -->|"M12 Per-Stage Egress Policy<br/>SSRF Guard · Always-On PII Redactor"| ExtAI["External AI Providers<br/>OpenAI · Azure OpenAI · External OCR"]

    Api -.->|"OTLP · --profile observability"| OTel["OTel Collector<br/>Prometheus · Alertmanager · Aspire"]
```

---

## Key Capabilities

### Pillar 1 — Document Intelligence & Cited Hybrid RAG
- **Open File-Type Model & Isolated Parsing:** Content-addressed SHA-256 blob store (Local FS or S3-compatible SeaweedFS) with magic-byte sniffing, denylists, and L0 storage for unknown types. Pure parsers handle `.pdf` (`PdfPig` with header/footer band and `NeedsOcr` detection), `.md` (`Markdig`), and plain text; out-of-process `Hemou.ParseWorker` enforces OS CPU/memory/timeout/temp-storage limits, zero network resolution, and Office XML / ZIP bomb & `../` path-traversal guards across `.docx`/`.xlsx`/`.pptx` (`DocumentFormat.OpenXml`), `.csv`/`.tsv`, `.json`/`.yaml`/`.xml`, `.html` (`AngleSharp`), `.eml` (`MimeKit`), and safe ZIP archives, alongside optional isolated Tesseract OCR (`--profile ocr`).
- **Config-Driven Classification, Extraction & Atomic Revisions:** Cheapest-first document classification (`ConfigRule` → `FeatureScore` → strict-JSON `LlmFallback`) and layered metadata extraction (`ZoneTemplate`, `SpecHeaderFooter`, `CertificateField`, `LabelPosition`, verbatim-grounded `LlmRegionFallback`) with normalized bounding boxes and PII tagging. Type-specific chunkers (`DrawingChunker`, `SpecificationClauseChunker`, `CertificateChunker`) and advisory-lock serialized `RevisionGroup` updates commit atomically with `retrieval.chunks` in one PostgreSQL transaction (Decision X1).
- **ACL-Pre-Filtered Hybrid Retrieval & Cited Answers:** SQL ACL-pre-filtered `pgvector` partial HNSW iterative scans (with exact fallback) + Postgres FTS (`tsv` GIN), rank-only RRF (`k=60`), and CPU-bounded `Microsoft.ML.OnnxRuntime` cross-encoder reranking with SHA-256 model verification. Allow-listed parameterized `StructuredMetadataQuery` (zero LLM SQL), `AbstentionPolicy`, 4096-token budget allocation, nonce-tagged untrusted-content delimiters, and side-by-side PDF.js / Markdown source preview & review queue (`/library`, `/review`).

### Pillar 2 — Enterprise Identity, Security & HITL Agent Workflows
- **OIDC/PKCE Auth, RBAC & OBO Tools:** Keycloak OIDC/PKCE (`angular-auth-oidc-client`) with runtime browser configuration via `/api/identity/oidc-config`, 5 realm roles (`Reader`, `Engineer`, `DocumentController`, `Approver`, `Admin`), persistent document/ancestor ACL overrides, and authenticated multipart uploads with magic-byte sniffing. Read tools (`get_asset_details`, `list_work_orders`, `get_change_request`) call `Hemou.MockInternalApi` using user-delegated JWT forwarding / RFC 8693 exchange.
- **Human-in-the-Loop Workflows & Crash-Safe Execution:** `Microsoft.Agents.AI.Workflows` state machine behind `IWorkflowRunner` gates write tools (`create_change_request`, `update_work_order`) behind explicit human approval with before/after `ActionDiff`, configurable Separation of Duties, `If-Match` ETag preconditions, bounded advisory dispatch leases, and single-transaction idempotency. Live per-event authorized SSE approval streams (`GET /api/approvals/stream`), inline chat approval cards, `/approvals` inbox, and `/workflows/:id` status tracking.
- **Tamper-Evident Audit, ASVS L2 & Compliance:** Transactional outbox (`hemou_meta.outbox_messages`) feeding append-only SHA-256 hash-chained audit logs (`audit.audit_entries` with mutation-blocking DB triggers), OWASP ASVS L2 security headers, per-user/IP rate limiting (`429` + `Retry-After`), `IPromptGuardrail` direct/indirect injection defenses, GDPR Data Subject Requests (`/privacy` export & delete with tombstoned audit payloads that preserve chain validity), and Admin-only audited ISO 27001 / SOC 2 access review reports.

### Pillar 3 — Track B Software Knowledge & GraphRAG
- **Hardened Git Sync & AST Code Indexing (`/code`):** Dedicated `SoftwareKnowledge` bounded context (`software_knowledge.*` schema) with a hardened bounded `git` CLI connector (hooks/filters/LFS/submodules/credential helpers disabled, bare-repo `git cat-file --batch`, partial fetch quotas, credential redaction, and ACL-only sync with zero re-embedding). Syntax-only AST parsing via Roslyn (`C#`) and `TreeSitter.DotNet` (`TypeScript`, `JavaScript`, `Python`, `Go`) feeds the `code` Retrieval profile with `simple` FTS, trigram symbol search, and offline immutable commit snapshots (`repo/path:Lx-Ly@commit`).
- **API Contracts & Automatic Query Routing (`/contracts`):** Parses OpenAPI 3.0/3.1, AsyncAPI 2.x/3.x, and Protobuf specs inside an immutable-snapshot `$ref`/import sandbox while keeping **Unknown (not declared)** distinct from **Anonymous (explicit)** effective auth. Deterministic-first `IQueryRouter` (LLM routing off by default) fuses ACL-pre-filtered `docs`, `code`, and `api_specs` branches via rank-only RRF, paired with a chat scope selector (`Auto (Router)` / `Docs` / `Code` / `API Specs`).
- **Service Dependency Graph & GraphRAG (`/impact`):** Static extraction of services, HTTP/gRPC endpoints, AMQP/Kafka channels/events, schemas, and datastores into per-repository graph slices with `declared`/`inferred`/`unresolved` provenance and commit-pinned evidence. Bounded PostgreSQL `WITH RECURSIVE` traversal enforces per-hop ACLs, cycle guards, depth/node/edge/timeout caps, and explicit truncation, feeding GraphRAG impact queries and the lazy-loaded Cytoscape.js **Impact Explorer**.

### Pillar 4 — Production Operations, External AI Governance & Runtime Split
- **Hardened Production Operations:** Identical non-root, read-only-root-FS application images built from digest-pinned third-party base images across local and production Compose (`cap_drop: ALL`, memory caps); cap-free Caddy TLS 1.2/1.3 reverse proxy with HSTS; fail-fast `ProductionConfigStartupValidator`, `DatabasePreflightChecker`, and DbUp pre-migration backup gate; permissive observability stack (OTel Collector, Prometheus, Alertmanager, Aspire Dashboard) with tested SLO alert rules; backup/restore, PITR, DR, chaos scripts (`scripts/ops/`), and Apache JMeter load plans (`tests/Hemou.LoadTests/`).
- **M12 External AI Ingestion & Egress Governance:** Per-profile, per-stage (`Embedding`, `Extraction`, `Ocr`) routing between local Ollama and external API-key providers (OpenAI, Azure OpenAI, OpenAI-compatible, external HTTP OCR) with default-deny source classification (`Public`/`Internal` opt-in; `Confidential`/`Restricted` rejected), `env:`/`file:` reference-only secrets (`RedactedSecret`), connect-time IP re-validation (`SocketsHttpHandler.ConnectCallback`) against SSRF/DNS rebinding, always-on pre-egress `ExternalEgressPiiRedactor`, embedding-dimension guards, and durable pre-egress outbox auditing.
- **O1 A1 Runtime Role Split & Postgres Backplane:** `Hemou:Runtime:Role` (`All` | `Api` | `Worker`) enables independent horizontal scaling of stateless HTTP/SSE API replicas and background workers without adding Redis or RabbitMQ. A PostgreSQL `LISTEN/NOTIFY` backplane relays Worker→API approval SSE events (`hemou_approval_events`) across split roles and handles fail-closed retrieval cache invalidation (`hemou_cache_epoch`, with optional retrieval caching currently gated to `Role=All`), while `FOR UPDATE SKIP LOCKED` and host advisory leases coordinate jobs and workflow dispatches.

<details>
<summary><strong>Key API Endpoints & Optional Docker Compose Profiles (<code>s3</code>, <code>ocr</code>, <code>observability</code>)</strong></summary>

| Domain | Endpoints |
| :--- | :--- |
| **Chat & Retrieval** | `POST /api/chat/stream` (SSE), `GET /api/chat/conversations`, `POST /api/chat/messages/{id}/feedback` |
| **Knowledge & Review** | `POST /api/ingestion/jobs`, `POST /api/ingestion/uploads`, `GET /api/knowledge/documents`, `GET /api/review/items` |
| **Identity & Privacy** | `GET /api/identity/oidc-config`, `GET /api/me`, `POST/GET /api/privacy/data-subject-requests`, `GET /api/privacy/data-subject-requests/{id}/export` |
| **Workflows & Approvals** | `GET /api/approvals`, `GET /api/approvals/{id}`, `POST /api/approvals/{id}/decision`, `POST /api/approvals/{id}/reauthorize`, `GET /api/approvals/stream` (SSE), `GET /api/workflows/{id}` |
| **Track B (Code, Contracts, Graph)** | `GET /api/code/repositories`, `POST /api/code/repositories/{name}/sync`, `GET /api/code/symbols`, `GET /api/code/snapshots/{repo}/{commit}/{*path}`, `GET /api/contracts`, `GET /api/contracts/{id}`, `GET /api/graph/limits`, `GET /api/graph/nodes`, `GET /api/graph/nodes/{id}/impact`, `GET /api/graph/edges/{id}/evidence` |
| **Admin, Audit, Eval & Health** | `/api/admin/*` (sources, jobs/retry, formats, types, profiles, AI providers + `POST /api/admin/ai-providers/{id}/test-connection`, `PUT /api/admin/index-profiles/{name}/providers`, `PUT /api/admin/sources/{name}/external-egress`, `GET /api/admin/access-review`), `GET /api/audit`, `POST /api/eval/runs`, `GET /api/health`, `GET /api/health/ai` |

```bash
# Start optional Apache-2.0 SeaweedFS S3 service (configure Hemou:BlobStore:Provider=S3 to use it)
docker compose -f docker-compose.yml -f docker-compose.local.yml --profile s3 up -d

# Start optional isolated concurrency-1 Tesseract OCR service (set Hemou:Ocr:Enabled=true to activate; off by default for 4.8 GB RAM budget)
docker compose -f docker-compose.yml -f docker-compose.local.yml --profile ocr up -d

# Start optional permissive observability stack (OTel Collector, Prometheus, Alertmanager, Aspire Dashboard)
docker compose -f docker-compose.yml -f docker-compose.local.yml --profile observability up -d
```

</details>

---

## Key Engineering Trade-Offs

| Decision | Why Chosen | Alternative & Trade-Off | ADR |
| :--- | :--- | :--- | :---: |
| **PostgreSQL `WITH RECURSIVE` Service Graph** | Runs on any managed Postgres (RDS, Neon) with zero extra engines; enforces per-hop ACLs via standard SQL joins & GIN array overlap; fits static graphs of thousands of nodes cleanly. | **Neo4j / Apache AGE:** Better for massive multi-million-node traversals, but adds another stateful datastore or unsupported extension and duplicates ACL enforcement. | [ADR 0014](docs/adr/0014-postgres-service-graph-and-graphrag.md) |
| **SQL ACL Pre-Filtering Before Ranking** | Filters unauthorized chunks, documents, and graph hops inside SQL (`allowed_principals && @Principals`) before HNSW/FTS ranking or recursive expansion — zero existence leaks or recall starvation. | **Post-Filtering in App Code:** Simpler queries, but top-K vector hits can be filled by unauthorized chunks (causing false abstentions) and risk timing/count side channels. | [ADR 0007](docs/adr/0007-hybrid-retrieval-and-cited-answers.md), [ADR 0014](docs/adr/0014-postgres-service-graph-and-graphrag.md) |
| **Out-of-Process `Hemou.ParseWorker` Subprocess** | Isolates complex Office/HTML/EML/CSV/JSON/YAML/XML and ZIP parsers under OS memory/CPU/timeout limits and zero network resolution; a parser crash or bomb never takes down `Hemou.Api`. | **In-Process Parsing:** Lower per-document spawn overhead, but a malformed Office/XML/ZIP bomb can OOM or crash the API process. | [ADR 0011](docs/adr/0011-provider-portability-and-resilience.md) |
| **Single-Transaction Knowledge → Retrieval Sync (X1)** | Updates `knowledge.documents`, `revision_groups`, and `retrieval.chunks` in one shared `NpgsqlConnection` UoW so superseded revisions never drift or serve stale search hits. | **Async Outbox for Doc Revisions:** Decouples write latency, but introduces stale-revision windows where superseded engineering drawings remain searchable. | [ADR 0003](docs/adr/0003-cqrs-efcore-write-dapper-read-dbup.md), [ADR 0006](docs/adr/0006-layered-document-intelligence.md) |
| **Connect-Time SSRF Guard, Ref-Only Secrets & Always-On PII Redactor** | `env:`/`file:` secret refs keep plaintext keys out of Postgres/logs; `ConnectCallback` re-validates resolved IPs at TCP connect time; built-in PII redaction defaults on for all external egress. | **DB-Encrypted API Keys (DataProtection):** Easier UI key entry, but introduces key-ring rotation complexity and larger blast radius on DB dump exposure. | [ADR 0016](docs/adr/0016-external-ai-ingestion-providers-and-egress-policy.md) |
| **Strictly Permissive OSS Dependency Policy** | Keeps self-hosted and commercial enterprise adoption legally frictionless using Apache-2.0/MIT/BSD components (SeaweedFS, Caddy, OTel, Prometheus, Aspire Dashboard, JMeter). | **MinIO / Grafana / Redis / Neo4j:** Richer out-of-the-box dashboards or ecosystems, but AGPL-3.0 / SSPL / source-available licenses trigger enterprise legal blocks. | [ADR 0011](docs/adr/0011-provider-portability-and-resilience.md), [ADR 0015](docs/adr/0015-production-readiness-and-compliance.md) |
| **Role Split (`All`, `Api`, `Worker`) + Postgres `LISTEN/NOTIFY` & `SKIP LOCKED`** | Unlocks independent API/Worker scaling, Worker→API SSE relay, and (`All`-role) fail-closed cache invalidation using the existing PostgreSQL HA cluster with zero extra broker ops. | **RabbitMQ / Kafka + Redis:** Higher extreme throughput and native consumer groups, but unnecessary operational footprint for single-VM to mid-scale enterprise clusters. | [ADR 0005](docs/adr/0005-postgres-skip-locked-queue.md), [ADR 0009](docs/adr/0009-agent-framework-workflows-and-approval-gates.md) |

---

## Tech Stack

| Layer | Technologies |
| :--- | :--- |
| **Backend** | .NET 10, ASP.NET Core Minimal APIs, `Mediator` (MIT source-generated), Polly v8, System.Threading.RateLimiting |
| **AI & Agents** | `Microsoft.Extensions.AI`, `Microsoft.Agents.AI.Workflows`, `OllamaSharp`, `Microsoft.ML.OnnxRuntime` (local cross-encoder reranker), OpenAI / Azure OpenAI / OpenAI-compatible adapters |
| **Persistence & Search** | PostgreSQL 17 + `pgvector` + `btree_gist` + `pg_trgm`, `EF Core` (write side), `Dapper` (read side), `DbUp` (25 SQL migrations), `AWSSDK.S3` (SeaweedFS Apache-2.0) / Local FS |
| **Document & Track B Parsing** | `PdfPig`, `Markdig`, `DocumentFormat.OpenXml`, `AngleSharp`, `MimeKit`, `CsvHelper`, `YamlDotNet`, Roslyn (`Microsoft.CodeAnalysis.CSharp`), `TreeSitter.DotNet`, `Microsoft.OpenApi`, `ByteBard.AsyncAPI.NET`, `protobuf-net.Reflection` |
| **Frontend** | Angular 21 (standalone components, signals, lazy routes), `angular-auth-oidc-client`, `pdfjs-dist`, `cytoscape`, `marked`, `dompurify`, Nginx unprivileged (`1.31-alpine`) |
| **Security & Identity** | Keycloak (OIDC/PKCE, 5 RBAC roles), `Microsoft.AspNetCore.Authentication.JwtBearer`, Caddy 2.9 (TLS 1.2/1.3, HSTS), gitleaks |
| **Observability & Ops** | OpenTelemetry (`OTLP`), Prometheus, Alertmanager, Aspire Dashboard, Docker Compose (local/prod overlays), `scripts/ops/` DR & chaos tooling |
| **Testing & CI** | xUnit, `WebApplicationFactory`, `Testcontainers.PostgreSql`, `NetArchTest.Rules`, Vitest, Playwright, Apache JMeter, GitHub Actions (6-job CI) |

---

## Quick Start

> **Prerequisites:** .NET 10 SDK and Docker Engine / Docker Desktop with ~4.8 GB RAM allocated for CPU-only local models (plus `curl` and `python3` if running `scripts/demo.sh`).

### 3-Command Local Stack

```bash
cp .env.example .env
docker compose -f docker-compose.yml -f docker-compose.local.yml up -d --build
docker exec hemou-ollama sh -c "ollama pull llama3.2:3b && ollama pull qwen3-embedding:0.6b"
```

Open `http://localhost:4200` in your browser (or `https://localhost:8443` through the Caddy TLS proxy). The base `docker-compose.yml` is not runnable on its own: always combine it with `docker-compose.local.yml` (local/offline) or `docker-compose.prod.yml` (production, see [deploy runbook](docs/runbooks/deploy.md)).

### One-Command Demo Mode (Keycloak + Mock Internal API + Synthetic Corpus)

```powershell
./scripts/demo.ps1
```

Or on Linux/macOS:

```bash
./scripts/demo.sh
```

This starts PostgreSQL, Ollama, Keycloak (with the imported `hemou` realm), `Hemou.MockInternalApi`, `Hemou.Api`, and `web`, generates and ingests the synthetic demo corpus, and prints all 7 demo user accounts (`reader`, `engineer`, `doccontrol`, `approver`, `admin`, `restricted-reader`, `engineering-lead` — password `HemouDemo!2026`).

> **Browser note:** The Angular chat client uses `crypto.randomUUID()`, which browsers restrict to secure contexts (`https://` or `http://localhost`). Access the UI via `http://localhost:4200` (not `0.0.0.0` or a plain HTTP LAN IP).

### Synthetic Corpus & Document Intelligence Walkthrough

```bash
dotnet run --project tools/Hemou.CorpusGenerator -- --CorpusGenerator:OutputPath samples/synthetic-corpus --CorpusGenerator:Seed 42
```

1. Ingest `samples/synthetic-corpus` via `POST /api/ingestion/jobs`.
2. Open `/library`, filter `Type = Drawing`, `Metadata Key = equipment_tag`, `Metadata Value = P-101` (US-4).
3. Open `1234-ME-DWG-001` detail to inspect confidence badges, PII tags, revision history (`Rev C` current), and admin chunks.
4. Open `/review` to inspect `NeedsReview` items with highlighted PDF regions and submit a versioned correction.

---

## Delivered Milestones

| Milestone | Scope | Release |
| :---: | :--- | :---: |
| M0 | Foundation (.NET 10 Minimal API, SSE chat, Ollama integration, Docker, Angular 21 shell) | `v0.1.0` |
| M1 | Ingestion core, open file-type model, SHA-256 blob store & DDD clean-architecture split | `v0.2.0` |
| M2 | Document intelligence (classification, title-block/certificate extraction, atomic revisions, PDF.js review queue) | `v0.3.0` |
| M3 | Hybrid search (ACL-pre-filtered HNSW + FTS + RRF + ONNX reranker), structured queries & cited answers | `v0.4.0` |
| M4 | Keycloak OIDC/PKCE, 5 RBAC roles, persistent ACL overrides & OBO read tools | `v0.5.0` |
| M5 | Agent Framework workflows, human approval gates, SoD, ETags, idempotency & live SSE approvals | `v0.6.0` |
| M6 | Transactional outbox, hash-chained immutable audit, OpenTelemetry, feedback & evaluation pipeline | `v0.7.0` |
| M7 | Multi-format isolated `ParseWorker`, safe ZIP, optional OCR, Admin UI, ASVS L2 hardening & resilience | `v0.8.0` |
| M8 | Track B: SoftwareKnowledge context, hardened Git sync, Roslyn + Tree-sitter AST indexing & Code Explorer | `v0.9.0` |
| M9 | Track B: OpenAPI/AsyncAPI/Protobuf contract parsing, deterministic query router & API Contracts UI | `v0.10.0` |
| M10 | Track B: PostgreSQL recursive-CTE service dependency graph, GraphRAG & Cytoscape.js Impact Explorer | `v0.11.0` |
| M11 | Production readiness: Caddy TLS, hardened images, permissive observability, DR/load tests, GDPR DSR & compliance pack | `v1.0.0` |
| M12 | External AI ingestion providers, `env:`/`file:` secret refs, SSRF defense & always-on pre-egress PII redaction | `v1.1.0` |
| O1 A1 | Runtime Role Split (`All`, `Api`, `Worker`), Postgres `LISTEN/NOTIFY` backplane, runtime `/api/identity/oidc-config`, `v1.1.1` base/dependency updates & `v1.1.2` docs/ERD sync | `v1.1.0`–`v1.1.2` |

---

## Documentation, Interactive Course & ERD

- **Visual Deep-Dives:** [Interactive Architecture Course (`docs/course/index.html`)](docs/course/index.html) · [Database ERD (`docs/db/erd.md`)](docs/db/erd.md) · [Architecture Decision Records (16 ADRs)](docs/adr/README.md) · [Changelog](CHANGELOG.md)
- **Architecture & Specifications:** [Product Requirements (PRD)](docs/PRD.md) · [Architecture Overview](docs/architecture.md) · [Domain Model & Bounded Contexts](docs/domain-model.md) · [Configuration Reference](docs/configuration.md) · [Security Model](docs/security.md) · [Assumptions & Decisions](docs/assumptions-and-decisions.md)
- **Verification & Operations:** [`v1.0.0` Sign-Off Checklist (PG-1–PG-8)](docs/v1.0.0-signoff.md) · [Evaluation Report](docs/evaluation-report.md) · [Capacity & Sizing (JMeter & Benchmark Results)](docs/capacity-and-sizing.md) · [Operations Runbooks](docs/runbooks/) · [Compliance Pack (ISO 27001 / SOC 2 / GDPR)](docs/compliance/README.md)
- **Repository Governance:** [Contributing](CONTRIBUTING.md) · [Security Policy](SECURITY.md) · [Code of Conduct](CODE_OF_CONDUCT.md) · [License (Apache-2.0)](LICENSE.txt)

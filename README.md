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

> **Prerequisites:** Docker Engine / Docker Desktop with ~4.8 GB RAM allocated for CPU-only local models.

```bash
cp .env.example .env
docker compose up -d
docker exec hemou-ollama sh -c "ollama pull llama3.2:3b && ollama pull qwen3-embedding:0.6b"
```

Open `http://localhost:4200` in your browser.

> **Browser note:** The Angular chat client uses `crypto.randomUUID()`, which browsers restrict to secure contexts (`https://` or `http://localhost`). Access the UI via `http://localhost:4200` (not `0.0.0.0` or a plain HTTP LAN IP).

---

## Features (M0–M1)

- **Open File-Type Model:** Content-addressed SHA-256 blob store (local filesystem or S3-compatible SeaweedFS) with magic-byte sniffing, configurable denylists, and L0 storage for unsupported formats.
- **Pure Parsers & Guards:** PDF (`PdfPig` with header/footer band detection and `NeedsOcr` detection), Markdown (`Markdig` with hierarchical section paths), and plain text with Unicode/control-char sanitization, timeout, byte, and page limits.
- **Structure-Aware Chunking & Embeddings:** Profile-driven token budgets (`400` target / `512` max / `50` intra-section overlap), batched embeddings (`qwen3-embedding:0.6b`, `1024` dims), and atomic Knowledge + Retrieval projection updates (Decision X1).
- **Durable Ingestion Queue:** PostgreSQL `FOR UPDATE SKIP LOCKED` job queue with crash recovery, incremental skip (`0` embedding calls on unchanged files or ACL-only updates), deletion reconciliation, and blob-store re-processing.
- **Read-Only Document Library & Jobs UI:** Angular standalone views for browsing, filtering, sorting, searching, downloading permitted documents, and monitoring/triggering ingestion jobs.
- **Streaming Chat & System Health:** SSE streaming chat (`POST /api/chat/stream`) and aggregated health (`GET /api/health`, `GET /api/health/ai`).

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
| M2 | Document intelligence (classification, title block/certificate extraction, revisions, review queue) | `v0.3.0` |
| M3 | Hybrid search (HNSW + FTS + RRF + reranker) and cited answers | `v0.4.0` |
| M4–M11 | Identity/Keycloak, workflows & approvals, audit/OTel/eval, more formats, Track B code/GraphRAG, production readiness | `v0.5.0`–`v1.0.0` |

---

## Documentation

- [Product Requirements (PRD)](docs/PRD.md)
- [Domain Model & Bounded Contexts](docs/domain-model.md)
- [Architecture Overview](docs/architecture.md)
- [Configuration Reference](docs/configuration.md)
- [Security Model](docs/security.md)
- [Assumptions & Decisions](docs/assumptions-and-decisions.md)
- [Architecture Decision Records (ADRs)](docs/adr/)
- [Contributing](CONTRIBUTING.md) · [Security Policy](SECURITY.md) · [Code of Conduct](CODE_OF_CONDUCT.md)

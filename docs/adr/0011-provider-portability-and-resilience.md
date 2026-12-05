# ADR 0011: Provider Portability, Isolated Parsing, Resilience, and Permissive Licensing

- **Status:** Accepted
- **Date:** 2026-12-01
- **Milestone:** M7 (`v0.8.0`)

## Context

M7 hardens Hemou for enterprise self-hosted and cloud-portable deployments (`NFR-PORT-1`, `NFR-REL-1`, `NFR-SEC-1`, `NFR-SEC-2`, `FT-1`–`FT-9`) while maintaining strict permissive-OSS licensing and bounded resource consumption on a 4.8 GB Docker budget.

## Decisions

### 1. Config-Only AI Provider Swapping & Independent Embedding Space
- `Hemou:Ai:Provider` / `Hemou:Ai:ChatProvider` supports `Ollama`, `AzureOpenAI`, `OpenAI`, and `CopilotSdk` via configuration only, with zero code changes (`NFR-PORT-1`).
- `CopilotSdk` is restricted strictly to chat completion (`IChatClient`) with built-in agentic tools disabled and per-user authentication via Microsoft Agent Framework.
- **Embedding space independence:** Swapping the active chat provider **never** alters the embedding model, dimensions, or vector index (`qwen3-embedding:0.6b`, 1024-d by default). Existing pgvector HNSW indexes remain valid across chat provider changes.

### 2. S3-Compatible Object Storage Portability via Existing `S3BlobStore` on SeaweedFS
- M7 reuses M1's `S3BlobStore` adapter and `Hemou:BlobStore` configuration namespace without introducing a second storage abstraction.
- **SeaweedFS** (`Apache-2.0`, optional Compose profile `s3`) is the reference S3-compatible object store. **MinIO is explicitly excluded** due to its AGPL-3.0 license.

### 3. Polly v8 Resilience, Dead-Lettering, and Keyword-Only Outage Fallback
- Outbound AI and HTTP calls are wrapped in Polly v8 resilience pipelines (bounded retries with exponential backoff + jitter, circuit breakers, and request timeouts) configured under `Hemou:Resilience`.
- `IngestionJob` tracks `RetryCount` and transitions poison jobs to `DeadLettered` once `RetryCount >= Hemou:Ingestion:MaxJobRetries`. Admins can inspect and retry `Failed` / `DeadLettered` jobs via `/api/admin/jobs/{id}/retry`.
- **Graceful degradation during embedding-provider outage:** When the embedding provider circuit is open or unreachable, hybrid search falls back to **authorized keyword-only FTS retrieval** (`retrieval.chunks` GIN `tsv` + ACL pre-filter) with **0 vector calls**, keeping search functional without compromising ACLs.

### 4. ACL-Aware Bounded Caching
- Embedding cache (`Hemou:Caching:EmbeddingCacheMaxEntries`) is bounded and keyed by `(embeddingModel, indexProfile, textHash)`.
- Optional retrieval cache (`Hemou:Caching:RetrievalCacheEnabled`, `RetrievalCacheTtlSeconds`) includes the caller's **authorization scope (principals)** and **index/profile/model versions** in its cache key, and is **invalidated immediately upon ACL revocation** so revoked documents never leak from cache.

### 5. Isolated, Resource-Limited Parsing Worker (`Hemou.ParseWorker`)
- Document parsing and ZIP archive extraction run out-of-process in `Hemou.ParseWorker` with hard CPU, memory (`WorkerMemoryMb`), timeout (`WorkerTimeoutSeconds`), and temp-storage quotas, **no network resolution** (no external DTD/entity/URL fetching), and **no active content execution**.
- Killing or crashing `Hemou.ParseWorker` never takes down `Hemou.Api`.
- Compressed Office XML (`.docx`, `.xlsx`, `.pptx`) and ZIP archives enforce cumulative decompressed byte budgets (`MaxExpandedOfficeBytes`, `MaxUncompressedBytes`), `MaxDepth`, `MaxEntryCount`, `MaxCompressionRatio`, and canonical path-traversal rejection.

### 6. Permissive-License-Only Policy
- All runtime and parser dependencies must use permissive OSS licenses (`MIT`, `Apache-2.0`, `BSD`, `MS-PL`). AGPL, GPL, and commercial dependencies are prohibited.
- **`.msg` L0 Storage Policy:** Proprietary Outlook `.msg` files are stored at **L0** (content-addressed blob storage + downloadable original, not parsed) when the only available `.msg` reader pulls `MPL`-licensed transitive dependencies (`OpenMcdf` `MPL-2.0` / `UTF.Unknown` `MPL-1.1` as documented in `docs/plans/m007-license-scan.md`), preserving strict `MIT`/`Apache-2.0`/`BSD`/`MS-PL` compliance for active parsing unless an exception is explicitly approved.

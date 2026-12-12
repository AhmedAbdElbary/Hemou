# ADR 0011: Provider Portability, Isolated Parsing, Resilience, and Permissive Licensing

- **Status:** Accepted
- **Date:** 2026-12-01
- **Milestone:** M7 (`v0.8.0`)

## Context

M7 hardens Hemou for enterprise self-hosted and cloud-portable deployments (`NFR-PORT-1`, `NFR-REL-1`, `NFR-SEC-1`, `NFR-SEC-2`, `FT-1`–`FT-9`) while maintaining strict permissive-OSS licensing and bounded resource consumption on a 4.8 GB Docker budget.

## Decisions

### 1. Config-Only AI Provider Swapping & Independent Embedding Space
- `Hemou:Ai:Provider` / `Hemou:Ai:ChatProvider` supports `Ollama`, `AzureOpenAI`, `OpenAI`, and `CopilotSdk` via configuration only, with zero code changes (`NFR-PORT-1`).
- `CopilotSdk` is restricted strictly to chat completion (`IChatClient`) with built-in agentic tools disabled (`GitHubCopilotChatAdapter` strips tools and forwards the caller's token per request).
- **Copilot SDK bridge boundary:** M7 ships the adapter and the `ICopilotSdkChatBridge` seam, not a working Copilot SDK / Microsoft Agent Framework integration. The default registration is `NotConfiguredCopilotChatBridge`, which **fails closed** (throws) on every call. Tests exercise the adapter against a fake bridge only, which proves tool stripping and token forwarding in the adapter but not SDK behavior. A real bridge implementation is deferred and must be added before `CopilotSdk` is offered as a supported provider.
- **Embedding space independence:** Swapping the active chat provider **never** alters the embedding model, dimensions, or vector index (`qwen3-embedding:0.6b`, 1024-d by default). Existing pgvector HNSW indexes remain valid across chat provider changes.

### 2. S3-Compatible Object Storage Portability via Existing `S3BlobStore` on SeaweedFS
- M7 reuses M1's `S3BlobStore` adapter and `Hemou:BlobStore` configuration namespace without introducing a second storage abstraction.
- **SeaweedFS** (`Apache-2.0`, optional Compose profile `s3`) is the reference S3-compatible object store. **MinIO is explicitly excluded** due to its AGPL-3.0 license.

### 3. Polly v8 Resilience, Dead-Lettering, and Keyword-Only Outage Fallback
- Outbound AI calls use Polly v8 resilience pipelines (bounded retries with exponential backoff + jitter, circuit breakers, and request timeouts) configured under `Hemou:Resilience`: embeddings use `EmbeddingPipeline`, and chat completions use `ChatPipeline` via `ResilientChatClient` around the production `IChatClient`. OpenAI and Azure OpenAI adapters also apply linked request deadlines. The Copilot SDK bridge is not configured in this milestone (see Section 1).
- Model output is checked by `IPromptGuardrail.EvaluateOutput` at the chat streaming boundary (`StreamChatReplyHandler`) before tokens reach the client.
- `IngestionJob` tracks `RetryCount` and transitions poison jobs to `DeadLettered` once `RetryCount >= Hemou:Ingestion:MaxJobRetries`. Admins can inspect and retry `Failed` / `DeadLettered` jobs via `/api/admin/jobs/{id}/retry`.
- **Graceful degradation during embedding-provider outage:** When the embedding provider circuit is open or unreachable, hybrid search falls back to **authorized keyword-only FTS retrieval** (`retrieval.chunks` GIN `tsv` + ACL pre-filter) with **0 vector calls**, keeping search functional without compromising ACLs.

### 4. ACL-Aware Bounded Caching
- Embedding cache (`Hemou:Caching:EmbeddingCacheMaxEntries`) is bounded and keyed by `(embeddingModel, indexProfile, textHash)`.
- Optional retrieval cache (`Hemou:Caching:RetrievalCacheEnabled`, `RetrievalCacheTtlSeconds`) includes the caller's **authorization scope (principals)** and **index/profile/model versions** in its cache key, and is **invalidated immediately upon ACL revocation** so revoked documents never leak from cache.
- Invalidation is centralized: `CacheInvalidatingRetrievalProjectionWriter` bumps the cache epoch **before** every retrieval projection write (chunks, ACL, revision status, metadata, deletes), and the unit of work bumps it again **after commit**, so a concurrent query cannot re-cache pre-commit results. Admin source ACL changes follow the same path.
- Publication is **epoch-fenced**: a query captures `CurrentEpoch` before its database read and stores its result with `TrySet(key, value, expectedEpoch)`. The store is refused if the epoch changed in the meantime; the check and the store are serialized with invalidation under one lock, so an in-flight read can never publish content that a later revocation removed.
- Parent ACL changes on archive/email documents propagate in the same unit of work to every descendant (`parent_document_id` traversal), including their retrieval chunk ACLs. Read paths (download, detail, preview, listing) also enforce every ancestor's ACL as defense in depth.
- The epoch is **per-instance**. `RetrievalCacheEnabled` therefore defaults to `false` and must stay disabled for multi-instance deployments until a shared invalidation channel exists.

### 4a. Admin Configuration Runtime Semantics (`FR-ADM-1`, US-6)
- Admin mutations are Mediator commands in `Hemou.Application.Admin`. Each commits through the unit of work and enqueues `AdminChangeAuditedV1` on the M6 outbox in the **same transaction**.
- Formats, document types/field schemas, templates, ingestion sources, and settings (OCR toggle, upload/worker limits, retrieval cache) apply **live**. The registries read a versioned `IAdminConfigurationSnapshotProvider` snapshot (appsettings baseline merged with DB overrides; DB wins, disabled entries removed), refreshed immediately after each admin commit and every 30 s for other instances.
- AI provider and index profile changes apply **on restart**. Changing an index profile's embedding model or dimensions requires a **reindex**, so the embedding space never changes silently.

### 4b. Measured Performance (100k chunks, 4.81 GB Docker cap; see `docs/plans/m007-benchmark-report.md`)
- Hybrid search p95 at concurrency 1: 108 ms DB-only / 100 ms DB + app pipeline (target < 500 ms, **pass**). At concurrency 4: 520 ms DB-only (**miss by 20 ms**), 246 ms DB + app pipeline (**pass**). The "DB + app pipeline" figures use a synthetic query embedding and exclude Ollama query embedding and answer generation; they are not full end-to-end search latency.
- Warm CPU TTFT p95 (`llama3.2:3b`, `num_ctx` 4096): 3.52 s (target < 8 s, **pass**). The cold model load of about 264 s is excluded and reported separately.
- Ingestion: in-process parse and chunk exceeds 20,000 pages/min (**pass**). The full pipeline (ParseWorker + real CPU embeddings + Postgres write, measured on 10 short HTML paragraphs counted as pages) reaches 36.7 pages/min (**miss**, CPU embedding-bound). Meeting ≥ 50 pages/min end-to-end requires a GPU or hosted embedding provider.
- **Coordinator acceptance:** the concurrency-4 DB-only p95 (520 ms) and full-pipeline CPU ingestion (36.7 pages/min) misses are accepted as the honest bounds of the 4.8 GB Docker, CPU-only reference host. They remain recorded as misses, not passes.

### 5. Isolated, Resource-Limited Parsing Worker (`Hemou.ParseWorker`)
- Document parsing and ZIP archive extraction run out-of-process in `Hemou.ParseWorker` with **no network resolution** (no external DTD/entity/URL fetching) and **no active content execution**.
- OS limits: on Windows the worker is assigned to a Job Object (memory, CPU rate, kill-on-close); if `SetInformationJobObject` or `AssignProcessToJobObject` fails, the worker is killed and the parse fails closed. On Linux/macOS the worker is launched under `ulimit -d` (data segment, from `WorkerMemoryMb`), `ulimit -t` (CPU seconds), and `ulimit -f` (file size). `RLIMIT_AS` (`ulimit -v`) is not used because CoreCLR reserves GC address space at startup and fails to start under it. `DOTNET_GCHeapHardLimit` and a wall-clock timeout (`WorkerTimeoutSeconds`) apply on all platforms.
- The temp-storage quota bounds the input copied to the worker's temp directory; it is not an OS directory quota.
- Killing or crashing `Hemou.ParseWorker` never takes down `Hemou.Api` (`ParseWorkerIsolationTests` kills the worker mid-parse while probing the live API).
- Archive lineage budgets (`MaxDepth`, cumulative entry count, cumulative expanded bytes) are shared across mixed nesting such as ZIP → EML → ZIP, so alternating container types cannot reset them. OCR image inputs enforce a pixel budget for PNG, JPEG, and TIFF and fail closed when dimensions cannot be read.
- Compressed Office XML (`.docx`, `.xlsx`, `.pptx`) and ZIP archives enforce cumulative decompressed byte budgets (`MaxExpandedOfficeBytes`, `MaxUncompressedBytes`), `MaxDepth`, `MaxEntryCount`, `MaxCompressionRatio`, and canonical path-traversal rejection.

### 6. Permissive-License-Only Policy
- All runtime and parser dependencies must use permissive OSS licenses (`MIT`, `Apache-2.0`, `BSD`, `MS-PL`). AGPL, GPL, and commercial dependencies are prohibited.
- **`.msg` L0 Storage Policy:** Proprietary Outlook `.msg` files are stored at **L0** (content-addressed blob storage + downloadable original, not parsed) when the only available `.msg` reader pulls `MPL`-licensed transitive dependencies (`OpenMcdf` `MPL-2.0` / `UTF.Unknown` `MPL-1.1` as documented in `docs/plans/m007-license-scan.md`), preserving strict `MIT`/`Apache-2.0`/`BSD`/`MS-PL` compliance for active parsing unless an exception is explicitly approved.

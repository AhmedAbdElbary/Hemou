# Hemou Architecture

Hemou is a **DDD + Clean Architecture modular monolith** organized into layer projects (`SharedKernel`, `Domain`, `Application`, `Infrastructure`, `Api`) and bounded-context namespaces (`Knowledge`, `Retrieval`, `Conversation`, `Workflow`, `Identity`, `Audit`, `Evaluation`, and `SoftwareKnowledge`).

## Layer Dependencies

```mermaid
flowchart LR
    Api[Hemou.Api<br/>Composition Root & Endpoints] --> App[Hemou.Application<br/>Commands · Queries · Contracts]
    Api --> Infra[Hemou.Infrastructure<br/>EF Core · Dapper · DbUp · AI · Storage · Parsers]
    Infra --> App
    Infra --> Dom[Hemou.Domain<br/>Aggregates · VOs · Repo Interfaces]
    App --> Dom
    App --> SK[Hemou.SharedKernel<br/>Entity · AggregateRoot · Result · ACL]
    Dom --> SK
```

Automated tests in `tests/Hemou.Architecture.Tests` enforce:
1. Inward-only dependencies across all assemblies.
2. Zero framework/vendor packages in `Hemou.SharedKernel` and `Hemou.Domain`.
3. Bounded-context isolation across `Domain`, `Application`, and `Infrastructure` (contexts may only depend on another context's `Hemou.Application.<Target>.Contracts` namespace).
4. Per-context PostgreSQL schemas (`knowledge.*`, `retrieval.*`) with no cross-schema SQL queries in Infrastructure context folders.

## Decision X1: Atomic Knowledge + Retrieval Transaction Flow

```mermaid
sequenceDiagram
    participant W as IngestionWorker
    participant U as EfCoreUnitOfWork
    participant K as IngestDocumentService
    participant E as BatchEmbeddingService
    participant R as PostgresRetrievalProjectionWriter
    participant DB as PostgreSQL (Single Tx)

    W->>U: BeginAsync()
    U->>DB: BEGIN TRANSACTION (shared NpgsqlConnection)
    W->>K: IngestFileAsync()
    K->>E: EmbedAsync(chunks)
    K->>DB: Save Document (knowledge.documents)
    K->>R: ReplaceDocumentChunksAsync(docId, chunks, acl)
    R->>DB: DELETE + INSERT retrieval.chunks (same tx)
    W->>U: SaveChangesAsync() + CommitAsync()
    alt Success
        U->>DB: COMMIT (both schemas updated atomically)
    else Failure / Exception
        U->>DB: ROLLBACK (neither documents nor chunks modified)
    end
```

See [docs/domain-model.md](domain-model.md) and [docs/adr/](adr/) for full design rationale.

## M3 Hybrid Retrieval & Cited Chat Flow

```mermaid
flowchart LR
    Q[User Question + Filters] --> R[IQueryRouter: docs]
    R --> D{Structured?}
    D -->|Yes| SQ[Parameterized Metadata Query<br/>retrieval.document_metadata + chunks]
    D -->|No| HS[SQL ACL Pre-Filter<br/>HNSW Iterative Scan / Exact Fallback + FTS]
    HS --> RRF[RRF Fusion: 1-based, k=60]
    RRF --> RNK[ONNX Cross-Encoder Reranker<br/>timeout -> RRF fallback]
    RNK --> ABS{AbstentionPolicy<br/>reranker or vec+FTS}
    SQ --> BUD[PromptTokenBudgetAllocator: 4096]
    ABS -->|Pass| BUD
    ABS -->|Fail| AB[Abstain cleanly]
    BUD --> PR[RagPromptBuilder<br/>nonce untrusted_source]
    PR --> LLM[Ollama llama3.2:3b]
    LLM --> SSE[SSE delta + citation + done]
```

## M9 Query Routing Across Index Profiles

```mermaid
flowchart LR
    Q[Question + chat scopes] --> RT{RuleAndLlmQueryRouter}
    RT -->|manual scopes| PL[QueryRoutingPlan + RoutingReason]
    RT -->|deterministic rules| PL
    RT -.->|optional LLM, off by default| PL
    PL --> B1[docs branch<br/>ACL pre-filter + hybrid]
    PL --> B2[code branch<br/>ACL pre-filter + hybrid]
    PL --> B3[api_specs branch<br/>ACL pre-filter + hybrid]
    B1 --> F[Rank-only RRF k=60]
    B2 --> F
    B3 --> F
    F --> C[Citations with indexProfile + api locator]
```

Each branch uses its own embedding model and FTS configuration, and cross-encoder reranking stays inside the branch. See [ADR 0013](adr/0013-api-contract-indexing-and-query-routing.md).

## M10 Service Graph and GraphRAG

```mermaid
flowchart LR
    S[Repository sync] --> R[RebuildRepositoryGraphSliceCommand<br/>AsyncAPI / OpenAPI+HTTP / gRPC / manifest+DB extractors]
    R --> W[(software_knowledge graph tables<br/>per-repo slice, advisory lock, acl_version)]
    Q[Impact question] --> RT{RuleAndLlmQueryRouter<br/>ImpactIntent}
    RT --> H[code + api_specs hybrid branches]
    RT --> G[GraphRagExpander<br/>single seed or fallback]
    G --> RS[IServiceGraphReadService<br/>recursive CTE, per-hop ACL, bounds]
    RS --> W
    H --> F[Rank-only RRF k=60<br/>graph evidence as extra list]
    G --> F
    F --> C[Potentially affected services + commit-pinned citations]
```

Every hop checks the edge ACL, the live repository ACL, and an authorized assertion on the target node, so hidden intermediates stop the walk. See [ADR 0014](adr/0014-postgres-service-graph-and-graphrag.md).

## O1 A1 Runtime Role Split & PostgreSQL Backplane

The same `Hemou.Api` executable supports three runtime roles via `Hemou:Runtime:Role`:
- **`All`** (default): runs HTTP API endpoints and background workers in a single process.
- **`Api`**: serves HTTP/SSE endpoints only and relays real-time approval updates from PostgreSQL.
- **`Worker`**: runs background ingestion, outbox dispatch, workflow recovery, expiry sweep, and retention workers without exposing user-facing HTTP endpoints.

```mermaid
flowchart LR
    ApiProc[Hemou.Api<br/>Role=Api] <-->|LISTEN/NOTIFY<br/>hemou_approval_events<br/>hemou_cache_epoch| PG[(PostgreSQL 17<br/>hemou_meta.retrieval_cache_state<br/>workflow.approval_requests)]
    WorkerProc[Hemou.Api<br/>Role=Worker] <-->|NOTIFY + Leases +<br/>Advisory Locks| PG
    WorkerProc --> Blobs[(Shared Blob Store<br/>S3 / SeaweedFS or opted-in shared volume)]
    ApiProc --> Blobs
```

Migrations are serialized with a PostgreSQL advisory lock (with non-transactional concurrent index creation in `0024_workflow_recovery_indexes.nontransactional.sql`). In split-role mode (`Api` / `Worker`), `LocalFileSystem` blob storage requires explicit opt-in (`Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole=true`), and `Hemou:Caching:RetrievalCacheEnabled` fails fast until cross-process cache invalidation (Work Item A2) is enabled.

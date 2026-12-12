# M7 PRD Performance Benchmark Report (`NFR-PERF-1`)

> Recorded from `tests/Hemou.Performance.Tests/PrdPerformanceBenchmarkTests.cs` (`[Trait("Category", "Performance")]`, excluded from default CI).
> All numbers below are **actual measured results** — including concurrency=4 DB-only p95 and full-pipeline CPU embedding throughput.

---

## 1. Hardware, Environment & Dataset

| Parameter | Value |
| :--- | :--- |
| **CPU** | Intel(R) Core(TM) i7-10750H CPU @ 2.60GHz (6 cores / 12 logical processors) |
| **Host RAM** | 47.87 GB |
| **Docker RAM Cap** | 4.81 GB (Docker Desktop WSL2 backend; workloads run one at a time) |
| **Runtime** | .NET 10.0 (`net10.0`), PostgreSQL 17 + pgvector (`pgvector/pgvector:pg17`), Ollama `0.40.18` (CPU-only, `num_gpu = 0`) |
| **100k-Chunk Dataset** | 1,000 documents × 100 chunks = **100,000 rows** in `retrieval.chunks`, 1024-dim **distinct** L2-normalized random vectors (`Random(12345)`), 50-term varied engineering vocabulary (`tsv` GIN indexed), 15-principal ACL distribution (`group:p0`..`group:p14`, ~35% per principal so a 2-principal caller sees ~58% of chunks), `ANALYZE` run after `COPY` + `ix_retrieval_chunks_docs_hnsw` build |
| **Search Sampling** | 10 warm-up queries, then **100 samples** at `concurrency = 1` and **100 samples** at `concurrency = 4` using distinct query vectors (`Random(99999)`) |
| **TTFT Sampling** | 1 untimed cold-load warm-up (recorded separately), then **20 streaming samples** (`llama3.2:3b`, `num_ctx = 4096`, CPU-only, ~1.5–2k token RAG prompt) |

---

## 2. Measured Results

### 2.1 100k-Chunk Hybrid Search (`< 500 ms` p95 target)

| Workload | Concurrency | p50 | p95 | p99 | Target (`< 500 ms` p95) |
| :--- | :---: | ---: | ---: | ---: | :---: |
| **DB-Only** (`SearchCandidatesAsync`) | `1` | 42.12 ms | **108.25 ms** | 236.25 ms | **PASS** |
| **DB + App Pipeline** (`HybridSearchQueryHandler`, synthetic query embedding, excl. Ollama embedding & generation) | `1` | 43.34 ms | **100.03 ms** | 152.56 ms | **PASS** |
| **DB-Only** (`SearchCandidatesAsync`) | `4` | 180.46 ms | **520.20 ms** | 605.89 ms | **MISS (+20.2 ms)** |
| **DB + App Pipeline** (`HybridSearchQueryHandler`, synthetic query embedding, excl. Ollama embedding & generation) | `4` | 166.01 ms | **245.65 ms** | 609.79 ms | **PASS** |

*Scope of the "DB + App Pipeline" rows:* the handler runs with `PerfDistinctEmbeddingService`, which returns a synthetic random query vector without calling Ollama. These rows therefore measure the database legs, RRF fusion, ACL filtering, and handler overhead only. They exclude real query embedding (CPU `qwen3-embedding:0.6b`) and answer generation, and are **not** a full end-to-end search latency.

*Note on prior run:* The initial 8,827 ms / 6,070 ms miss was caused by seeding 100,000 **identical** vectors (causing HNSW graph traversal to degenerate), NOT a missing HNSW index — migration `0006_hybrid_retrieval_and_conversations.sql` already defines `ix_retrieval_chunks_docs_hnsw` on `(embedding::vector(1024)) vector_cosine_ops WHERE index_profile = 'docs' AND vector_dims(embedding) = 1024`, and Postgres uses it on the parameterized `SearchCandidatesAsync` query (verified below).

### 2.2 CPU Ingestion Throughput (`>= 50 pages/min` target, excl. OCR)

| Pipeline Mode | Sample | Throughput | Elapsed | Target (`>= 50 pages/min`) |
| :--- | :---: | ---: | ---: | :---: |
| **In-Process Parse + Chunk** (`PdfPigDocumentParser` + `StructureAwareChunker`) | 100 PDF pages | **20,734.3 pages/min** | 289.4 ms | **PASS** |
| **Full Pipeline** (`Hemou.ParseWorker` OS process + chunking + real CPU Ollama `qwen3-embedding:0.6b` + Postgres write) | 10 short HTML paragraphs (1 paragraph = 1 "page"; not a standardized page workload) | **36.7 pages/min** | 16,370.6 ms | **MISS (CPU embedding bound)** |

### 2.3 CPU TTFT (`llama3.2:3b`, `num_ctx = 4096`, `< 8 s` p95 target)

| Phase | Sample | p50 | p95 | Target (`< 8 s` p95) |
| :--- | :---: | ---: | ---: | :---: |
| **Cold-Load + First-Token Warm-Up** (untimed) | 1 | 263.84 s | — | *(excluded from steady-state)* |
| **Warm Steady-State CPU TTFT** (~1.5–2k token RAG prompt) | 20 | **2.85 s** (2,846.7 ms) | **3.52 s** (3,522.2 ms) | **PASS** |

### 2.4 Accepted Misses (Coordinator acceptance)

The M7 Coordinator accepted the following measured misses as honest bounds of the 4.8 GB Docker, CPU-only reference host. They are not claimed as passes:

- **Concurrency-4 DB-only search p95 = 520.20 ms** (target < 500 ms; miss by 20.2 ms).
- **Full-pipeline CPU ingestion = 36.7 pages/min** (target ≥ 50 pages/min; bound by CPU embedding). Meeting the target requires a GPU or hosted embedding provider.

---

## 3. `EXPLAIN (ANALYZE, BUFFERS)` Plans (100k Distinct Chunks)

### 3.1 Vector Leg (`ix_retrieval_chunks_docs_hnsw` with `hnsw.iterative_scan = strict_order`, `ef_search = 40`)

```text
Limit  (cost=13.80..545.85 rows=40 width=32) (actual time=7.103..22.717 rows=40 loops=1)
  Buffers: shared hit=352 read=1610
  ->  Index Scan using ix_retrieval_chunks_docs_hnsw on chunks c  (cost=13.80..3937.69 rows=295 width=32) (actual time=7.099..22.696 rows=40 loops=1)
        Order By: ((embedding)::vector(1024) <=> '[...]'::vector)
        Filter: (is_current_revision AND (allowed_principals && '{group:p0,group:p1}'::text[]))
        Rows Removed by Filter: 33
        Buffers: shared hit=352 read=1610
Planning:
  Buffers: shared hit=117 read=25 dirtied=1
Planning Time: 2.825 ms
Execution Time: 22.927 ms
```

### 3.2 FTS Leg (`ix_retrieval_chunks_tsv_gin`)

```text
Limit  (cost=2791.36..2791.46 rows=40 width=20) (actual time=18.724..18.730 rows=40 loops=1)
  Buffers: shared hit=7 read=672
  ->  Sort  (cost=2791.36..2792.26 rows=360 width=20) (actual time=18.722..18.725 rows=40 loops=1)
        Sort Key: (ts_rank_cd(c.tsv, '''centrifug'' & ''cavit'''::tsquery)) DESC
        Sort Method: top-N heapsort  Memory: 29kB
        Buffers: shared hit=7 read=672
        ->  Bitmap Heap Scan on chunks c  (cost=989.43..2779.98 rows=360 width=20) (actual time=16.219..18.609 rows=251 loops=1)
              Recheck Cond: (tsv @@ '''centrifug'' & ''cavit'''::tsquery)
              Filter: (is_current_revision AND (allowed_principals && '{group:p0,group:p1}'::text[]) AND (index_profile = 'docs'::text))
              Rows Removed by Filter: 207
              Heap Blocks: exact=442
              Buffers: shared hit=7 read=672
              ->  Bitmap Index Scan on ix_retrieval_chunks_tsv_gin  (cost=0.00..989.34 rows=610 width=0) (actual time=16.129..16.130 rows=458 loops=1)
                    Index Cond: (tsv @@ '''centrifug'' & ''cavit'''::tsquery)
                    Buffers: shared hit=4 read=233
Planning:
  Buffers: shared hit=20 read=2
Planning Time: 1.085 ms
Execution Time: 18.763 ms
```

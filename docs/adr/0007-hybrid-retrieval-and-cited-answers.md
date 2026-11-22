# ADR 0007: Hybrid Retrieval, RRF, ONNX Reranker, and Cited Answers

- **Status:** Accepted (Milestone M3, `v0.4.0`)
- **Context:** Engineering Q&A requires high recall on both semantic queries and exact identifier/clause lookups, strict SQL ACL pre-filtering without existence leaks, structured metadata queries without SQL injection, and verifiable inline citations.

## Decisions

1. **Decision X1 Metadata Projection (`retrieval.document_metadata`):**
   - `IRetrievalProjectionWriter` is extended with `UpsertDocumentMetadataAsync` and `DeleteDocumentMetadataAsync` and invoked atomically inside the same UoW transaction across all Knowledge mutations (`IngestDocumentService`, `RevisionGroupingService`, `SubmitReviewDecisionHandler`).
   - Retrieval filters (`document_type`, `source`, `is_current_revision`, JSONB metadata predicates) and `StructuredMetadataQuery` read only `retrieval.chunks` and `retrieval.document_metadata` — zero cross-context joins into `knowledge.*`.

2. **Partial Expression HNSW Index & Iterative Scan with Exact Fallback:**
   - `ix_retrieval_chunks_docs_hnsw` indexes `(embedding::vector(1024)) vector_cosine_ops` with partial predicate `WHERE index_profile = 'docs' AND vector_dims(embedding) = 1024`.
   - `PostgresHybridSearchReadStore` enforces `allowed_principals && @principals` in SQL **before** vector/FTS ranking, enables transaction-local `SET LOCAL hnsw.iterative_scan = strict_order` with bounded `hnsw.ef_search` (1–1000) and `hnsw.max_scan_tuples`, and falls back to an exact ACL-filtered scan when the iterative scan budget exhausts.
   - FTS uses `websearch_to_tsquery(@fts_config::regconfig, @query_text)` + `c.fts_config = @fts_config::regconfig` so `ix_retrieval_chunks_tsv_gin` remains eligible.

3. **RRF Fusion & Local ONNX Cross-Encoder Reranking:**
   - `RrfFusionRanker` uses 1-based ranks, `k=60`, configurable weights (supporting `0` for one branch), chunk deduplication, and deterministic tie-breaks (`RrfScore` desc → `VectorScore` desc → `FtsScore` desc → `ChunkId` asc).
   - `OnnxCrossEncoderReranker` uses `Microsoft.ML.OnnxRuntime` (MIT) with quantized `cross-encoder/ms-marco-MiniLM-L6-v2` (Apache-2.0) provisioned into a read-only model volume (`scripts/download-reranker-model.ps1` with pinned HuggingFace commit + SHA-256 manifest + `-VerifyOnly` offline mode), startup SHA-256 checksum validation (`model.onnx`, `tokenizer.json`, `config.json`), bounded candidates/sequence/threads/concurrency, and graceful timeout fallback to RRF order (`RunOptions.Terminate = true` + `WaitAsync` deadline race). Note: the CI benchmark uses a fake `ICrossEncoderScorer` and native ONNX CPU/RSS calibration was not measured against real model weights.

4. **Abstention Semantics (Separate from RRF):**
   - `AbstentionPolicy` decides from the calibrated reranker score threshold (`Hemou:Chat:AbstentionRerankerThreshold`), or when the reranker is disabled/timed out, from minimum vector similarity AND keyword (FTS) hit — **never** from RRF scores.

5. **Parameterized Structured Metadata Queries (`FR-RET-6`):**
   - `StructuredMetadataQuery` translates only allow-listed document types, fields (`MetadataQueryAllowList`), and typed operators into parameterized SQL against `retrieval.document_metadata` + `retrieval.chunks`, dropping any row without an authorized evidence chunk so every structured answer carries valid citations.

6. **Conversation Aggregate, Untrusted Delimiters & ACL Re-Verification:**
   - `Conversation` enforces owner-only access and requires every `Citation.ChunkId` to belong to the turn's verified evidence set.
   - `RagPromptBuilder` wraps retrieved evidence in nonce-tagged `<untrusted_source nonce="...">...</untrusted_source nonce="...">` tags and neutralizes `<` in untrusted text.
   - `GetConversationQuery` and `StreamChatReplyHandler` re-verify citation chunk ACLs via `IChunkAclVerifier` on every history read and prompt assembly, redacting revoked citations and assistant content.

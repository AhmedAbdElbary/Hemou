# M3 Prep Digest — Hybrid Search & Cited Answers (`v0.4.0`)

**Spec:** `docs/milestones/M003-hybrid-search-cited-answers.md` | **Domain Model:** `docs/domain-model.md`
**Branch:** `feature/m3-hybrid-search-cited-answers` (branched from verified M2 HEAD)
**Primary PRD IDs (12):** `FR-RET-1`..`FR-RET-4`, `FR-RET-6`, `FR-CHAT-2`..`FR-CHAT-4`, `FR-CHAT-6`, `FT-9`, `NFR-A11Y-1`, `NFR-I18N-1`
**Extensions:** `FR-CHAT-1` (`citation` SSE event), `FR-LIB-2` (source preview in detail page), `FR-RET-5` (pass-through `IQueryRouter` seam targeting `docs`)
**User Stories:** **US-1** (current drawing rev + what changed), **US-2** (certs expiring in 30 days), **US-3** (piping spec weld inspection clause)

---

## 1. Recommended 3-Phase Split for Optimized Plan A (≤4 Opus Turns)

| Phase | Spec Commits | Scope & Core Deliverables | Key Gate Checks |
| :---: | :---: | :--- | :--- |
| **Phase A** | **C1, C2, C3** | DbUp migration `0003`: partial expression HNSW index for `docs` (`vector(1024)` cast), Retrieval-owned `retrieval.document_metadata` projection table (synced atomically under X1 — zero joins into `knowledge.*`), `conversation.conversations`, `messages`, `message_citations`; `HybridSearchQuery` + `DocsOnlyQueryRouter` + `PostgresHybridSearchReadStore` (SQL ACL pre-filter BEFORE ranking, transaction-local pgvector iterative scan in strict order + bounded `ef_search`/scan limits + exact ACL-filtered fallback) + `RrfFusionRanker` (1-based, k=60, dedupe, deterministic ties, separate from abstention); `OnnxCrossEncoderReranker` (quantized `cross-encoder/ms-marco-MiniLM-L6-v2` Apache-2.0, read-only model volume, startup SHA-256 checksums, 10–20 candidates, CPU thread/concurrency/timeout bounds + fallback to RRF) | `dotnet build -warnaserror`, `Hemou.Architecture.Tests`, Testcontainers ~100k-chunk/<1%-ACL iterative-scan HNSW plan + exact-kNN recall + 0 leaks test, RRF unit tests, ONNX checksum & timeout-fallback tests, CPU pipeline benchmark |
| **Phase B** | **C4, C5, C6** | Safe parameterized `StructuredMetadataQuery` on Retrieval's `document_metadata` projection (allow-listed types/fields/operators, zero LLM SQL, ACL pre-filtered, returns authorized evidence chunk IDs + field locators for citation invariant); `Conversation` aggregate (`Message`, `Citation`, owner-only + verified chunk-ID invariants); `PromptTokenBudgetAllocator` (fits system, bounded history, question, packed context ~4–5 chunks, citations, structured rows, output reserve inside `num_ctx 4096`); `RagPromptBuilder` (untrusted-content delimiters, server-owned ACL); `AbstentionPolicy` (**calibrated reranker score**, NOT RRF; vector+keyword fallback); `EfConversationRepository` + `GetConversationQuery` (**re-checks evidence ACLs on every history read & prompt assembly**, hiding revoked citations/snippets/content); gated APIs (`/chat/stream`, `/conversations/*`, `/documents/{id}/preview`) | Full `dotnet test`, US-2 expiring certs with evidence chunk IDs, long-history 4096-token budget test, unrelated-query abstention test, adversarial prompt-injection test, revoke-ACL-and-reload/continue conversation security test |
| **Phase C** | **C7, C8 + assumptions** | Angular `ConversationSidebarComponent`, `CitationChipsComponent`, `SourcePreviewDrawerComponent` (reuses M2 `pdfjs-dist` viewer jumping to page + bbox, sanitized Markdown stripping `<script>`, text fallback, ACL download), `ChatFilterBarComponent` (type/source/includeSuperseded), externalized `en.json` i18n (`NFR-I18N-1`), WCAG 2.1 AA keyboard nav + ARIA live region (`NFR-A11Y-1`), Playwright e2e for US-1/US-2/US-3; ADR `0007`, `docs/architecture.md`, `docs/configuration.md`, `README.md`, `docs/assumptions-and-decisions.md` | `ng lint/test/build`, XSS sanitization unit tests, ARIA live-region tests, Playwright US-1/2/3 smoke tests |

---

## 2. Critical Pitfalls & Non-Negotiables (Opus Risk Checklist)

1. **Zero cross-context SQL joins:** Retrieval filters/structured queries MUST read Retrieval-owned `retrieval.chunks` + `retrieval.document_metadata` (kept in sync atomically under X1), never `knowledge.documents`.
2. **HNSW selective ACL starvation:** Must configure transaction-local pgvector 0.8.7 iterative scan (`strict_order`) + bounded scan limit + exact ACL-filtered fallback, and verify the actual query plan uses the partial `docs` HNSW index on a ~100k-row/<1%-ACL fixture.
3. **Abstention score semantics:** NEVER threshold on RRF rank score — use calibrated reranker score (with defined vector+keyword fallback when reranker is disabled/times out).
4. **4096-token context window (`num_ctx=4096`):** Enforce total token-budget allocation (system + history + question + chunks + citations + output reserve).
5. **Revocation on saved conversations:** Re-verify evidence ACLs on every history read AND prompt assembly; suppress revoked citations, snippets, and affected assistant content.
6. **Target ACs (11):** `AC-M3-1`..`AC-M3-6`, `AC-M3-7a`, `AC-M3-7b`, `AC-M3-8`, `AC-M3-9`, `AC-M3-10`.

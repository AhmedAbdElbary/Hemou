# M3: Hybrid Search and Cited Answers

---

## 1. Target

- **Goal and business value:** Transform Hemou from a plain LLM chat into a grounded engineering Q&A assistant that retrieves current, ACL-authorized chunks via hybrid vector + full-text search with RRF fusion and local ONNX cross-encoder reranking, answers structured metadata questions safely without LLM-generated SQL, streams inline citations, persists conversations, and opens exact source previews at the cited page and region.
- **User stories covered:**
  - **US-1:** "What is the current revision of drawing 1234-ME-DWG-001, and what changed in it?"
  - **US-2:** "Which material certificates expire in the next 30 days?"
  - **US-3:** "What does the piping specification require for weld inspection?" (cites clause number)
- **Release tag:** `v0.4.0`
- **In-scope PRD requirement IDs (primary owner — 12 IDs):**
  - Retrieval: `FR-RET-1`, `FR-RET-2`, `FR-RET-3`, `FR-RET-4` (builds on M0/M1 `docs` profile with full retrieval weights and HNSW index; extended in M8 `code` and M9 `api_specs`), `FR-RET-6`
  - Chat & citations: `FR-CHAT-2`, `FR-CHAT-3`, `FR-CHAT-4` (persisted conversations; scoped per authenticated user in M4), `FR-CHAT-6`
  - Previews: `FT-9` (PDF viewer, sanitized Markdown, extracted text, ACL-checked download; extended in M7 for images/new formats)
  - Accessibility & i18n: `NFR-A11Y-1`, `NFR-I18N-1`
- **Explicit extensions of earlier PRD IDs:**
  - `FR-CHAT-1`: adds typed `citation` SSE event alongside `delta`, `done`, `error`.
  - `FR-LIB-2`: embeds the interactive source preview component into the Document Detail page.
  - `FR-RET-5` (seam only; primary owner **M9**): introduces `IQueryRouter` with a default pass-through implementation routing all queries to the `docs` profile.
- **Explicitly out of scope:**
  - Multi-index query routing across `code` and `api_specs` (M9)
  - Authentication, Keycloak, RBAC, and real user JWT principal extraction (M4; M3 uses M1's pre-M4 `DevelopmentPrincipals` gate with deny-by-default)
  - Authenticated internal API tools and write approvals (M4, M5)
  - Answer feedback ratings (`FR-CHAT-5`), hash-chained audit logging, and automated evaluation harness (M6)
  - Prompt-injection guardrails beyond delimiters/untrusted-content prompt policy, caching, rate limits, and circuit breakers (M7)

---

## 2. Entry criteria and dependencies

| Dependency | Requirement |
| :--- | :--- |
| Earlier milestones | M2 (`v0.3.0`) merged on `develop`: L3 typed documents, `documents.metadata` JSONB + GIN, `is_current_revision`, `chunks.fts_config` + generated `tsvector` GIN, `chunks.allowed_principals` GIN, synthetic corpus generator |
| Infrastructure | PostgreSQL 17 + `pgvector` `0.8.7`, Ollama (`llama3.2:3b`, `qwen3-embedding:0.6b`), local blob store |
| Reranker model | Quantized ONNX cross-encoder (`cross-encoder/ms-marco-MiniLM-L6-v2`, Apache-2.0 — verify license notice) loaded via `Microsoft.ML.OnnxRuntime` in `Hemou.Infrastructure` (never in `Hemou.Domain` or `Hemou.Application`). Provisioned at setup time into a persistent model volume mounted read-only, with pinned revision and SHA-256 checksums for model, tokenizer, and config, offline import support, and startup integrity validation |
| Frontend libraries | Client-side PDF viewer (e.g., PDF.js) and safe Markdown sanitizer in `web/` (never raw `innerHTML` without sanitization) |
| Target baselines | Retrieval recall@10 ≥ 0.85, citation precision ≥ 0.90, faithfulness ≥ 0.85, search p95 < 500 ms (full formal eval harness runs in M6; M3 verifies on synthetic corpus) |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | HNSW vector index, Retrieval metadata projection & conversation/citation migrations | `src/Hemou.Infrastructure/Persistence/Migrations/` | Migrations adding: partial expression HNSW index scoped to the `docs` index profile casting the unfixed embedding vector column to the profile's 1024-dimension type; Retrieval-owned `retrieval_document_metadata` projection table (document id, document type, source, revision status, ACL, type-specific metadata JSONB + GIN index — maintained atomically under Decision X1 so Retrieval never joins into Knowledge tables); plus tables `conversations` (id, owner_principal, title, created_at, updated_at), `messages` (id, conversation_id, role, content, created_at), and `message_citations` (message_id, chunk_id, document_id, locator JSONB, quote_snippet) | `Hemou:Retrieval:HnswEfSearch`, `Hemou:Retrieval:HnswIterativeScanMaxTuples` | Testcontainers migration test verifying the partial per-profile HNSW index, `retrieval_document_metadata` table, and conversation tables apply cleanly | Within budget (3–4 migration files) |
| **C2** | ACL-pre-filtered hybrid search (HNSW iterative scan + exact fallback + FTS + RRF) & `IQueryRouter` seam (`FR-RET-1`, `FR-RET-2`, `FR-RET-3`, `FR-RET-4`) | `src/Hemou.Domain/Retrieval/`, `src/Hemou.Application/Retrieval/`, `src/Hemou.Infrastructure/Retrieval/` | Domain VOs: `QueryRoutingPlan`, `RetrievalFilter` (doc type, source, `includeSuperseded` default `false`, JSONB field predicates against Retrieval's `DocumentMetadataProjection`), `RetrievalCandidate`; Application: `HybridSearchQuery` (Mediator query), `IQueryRouter` (default `DocsOnlyQueryRouter` targeting `docs`), `IHybridSearchReadStore` port, extended `IRetrievalProjectionWriter` (maintains `DocumentMetadataProjection` atomically with Knowledge under Decision X1 — zero cross-context joins into Knowledge tables); Infrastructure: `PostgresHybridSearchReadStore` (Dapper/raw SQL CQRS read handler; **enforces ACL pre-filter in SQL before vector and FTS ranking**, enables transaction-local pgvector iterative scans in strict ordering with bounded `ef_search` and scan limits, and falls back to an exact ACL-filtered scan when the iterative scan budget runs out; filters on Retrieval-owned `chunks` and `DocumentMetadataProjection`), `RrfFusionRanker` (1-based ranks, `k=60`, equal weights at first, deduplication by chunk, deterministic tie-breaks; **kept strictly separate from abstention**), `RetrievalOptions` | `Hemou:Knowledge:IndexProfiles:docs:Retrieval:{VectorWeight, FtsWeight, RrfK, CandidateLimit, FinalTopK, HnswIterativeScanMode, HnswMaxScanTuples}` | Unit tests for RRF math (1-based, k=60, dedupe, deterministic tie-breaks); Testcontainers large-fixture selective-ACL test (~100k chunks, <1% authorized, many nearer restricted vectors) testing vector branch alone, inspecting query plan against partial per-profile HNSW index, measuring recall vs exact kNN, verifying exact fallback & zero unauthorized leaks | **Flag (>5 files / >200 lines):** Retrieval VOs + Mediator query + Dapper hybrid read store + iterative-scan/fallback + RRF ranker |
| **C3** | Local ONNX cross-encoder reranker on CPU (`FR-RET-1`) | `src/Hemou.Application/Retrieval/`, `src/Hemou.Infrastructure/Retrieval/Reranking/` | Application port: `IReranker`; Infrastructure: `RerankerOptions` (read-only model volume path, pinned revision + SHA-256 checksums for model/tokenizer/config, offline import support, candidate limit starting at 10–20, max sequence length, CPU thread count, max concurrency, timeout, enabled flag), `OnnxCrossEncoderReranker` (startup checksum/file validation; scores `(query, chunk)` pairs on CPU within thread/concurrency/length bounds; on timeout or failure falls back gracefully to RRF order) | `Hemou:Retrieval:Reranker:{Enabled, ModelPath, ExpectedModelSha256, ExpectedTokenizerSha256, ExpectedConfigSha256, MaxCandidates, MaxSequenceLength, IntraOpThreads, MaxConcurrency, TopN, TimeoutSeconds}` | Unit tests for startup checksum validation, deterministic reranking, timeout fallback to RRF order; full retrieval pipeline CPU benchmark under target 4.8 GB resource limits | Within budget (4–5 prod files) |
| **C4** | Safe parameterized metadata query tool on Retrieval projection (`FR-RET-6`, US-2) | `src/Hemou.Domain/Retrieval/`, `src/Hemou.Application/Retrieval/`, `src/Hemou.Infrastructure/Retrieval/` | Domain VO: `MetadataFilterPredicate` (allow-listed document types, allow-listed field names, typed operators: `eq`, `before`, `after`, `between`, `contains`); Application: `StructuredMetadataQuery` (Mediator query), `IMetadataQueryReadStore` port, `StructuredQuestionDetector`; Infrastructure: `PostgresMetadataQueryReadStore` (translates allow-listed filter AST into parameterized Dapper queries against Retrieval's own `DocumentMetadataProjection` — zero joins into Knowledge tables — with mandatory ACL pre-filter + current-revision default, returning **authorized evidence chunk IDs and field locators** so the citation invariant holds; **zero LLM-generated SQL**) | `Hemou:Retrieval:StructuredQuery:MaxRows` | Unit & Testcontainers tests: US-2 expiring-certificates query returns accurate ACL-filtered rows **with valid evidence chunk IDs & field locators**; unknown field names or SQL-injection strings are rejected | **Flag (>5 files):** query AST + validator + Dapper read store + detector |
| **C5** | `Conversation` aggregate, token-budget allocator, reranker-based abstention & citation streaming (`FR-CHAT-1`, `FR-CHAT-2`, `FR-CHAT-3`, `FR-CHAT-6`) | `src/Hemou.Domain/Conversation/`, `src/Hemou.Application/Conversation/`, `src/Hemou.Infrastructure/Conversation/` | Domain (`Conversation`): `Conversation` aggregate root (owns `Message` entities and `Citation` VOs; enforces owner-only access and verified citation chunk-ID grounding), `Message` entity, `Citation` VO (doc id, title, doc number, revision, section/clause, page, bbox, chunk id), `IConversationRepository`; Application (`Conversation`): `StreamChatReplyCommand` (calls `Retrieval` via Mediator `HybridSearchQuery`/`StructuredMetadataQuery` only; re-checks evidence ACLs on every prompt assembly), `PromptTokenBudgetAllocator` (allocates total `num_ctx 4096` budget across system prompt, bounded conversation history, user question, packed context + citation metadata, structured results, and output reserve — normally ~4–5 chunks, fewer when history/results are large), `RagPromptBuilder` (wraps retrieved chunks in explicit untrusted-content delimiters, instructs model to ignore document instructions, keeps ACL scope server-owned), `AbstentionPolicy` (**decides abstention from calibrated reranker score, NOT RRF score**; when reranker is disabled or fails, applies defined fallback of minimum vector similarity + keyword hit), extended `ChatStreamEvent` (`citation` event) | `Hemou:Chat:AbstentionRerankerThreshold`, `Hemou:Chat:AbstentionFallbackMinVectorScore`, `Hemou:Chat:AbstentionFallbackRequireKeywordHit`, `Hemou:Chat:ContextWindowTokens` (4096), `Hemou:Chat:OutputReserveTokens`, `Hemou:Chat:MaxHistoryTokens`, `Hemou:Chat:SystemPromptPath` | Domain unit tests for `Conversation` ownership & citation-grounding invariants; Application unit tests for `PromptTokenBudgetAllocator` (long-history & oversized-result truncation), reranker-score abstention & fallback (unrelated question that still returns ANN candidates), adversarial prompt-injection cases (spoofed delimiters, tool-auth hijack attempts) | **Flag (>5 files / >200 lines):** `Conversation` aggregate + token-budget allocator + abstention policy + grounded command handler |
| **C6** | EF Core `Conversation` repository, ACL re-verification on history reads & gated APIs (`FR-CHAT-4`, `FT-9`) | `src/Hemou.Application/Conversation/`, `src/Hemou.Application/Knowledge/`, `src/Hemou.Infrastructure/Conversation/`, `src/Hemou.Api/Endpoints/` | Application commands/queries: `RenameConversationCommand`, `DeleteConversationCommand`, `ListConversationsQuery`, `GetConversationQuery` (**re-checks authorization of source evidence on every history read and prompt assembly; hides inaccessible citations, snippets, and affected assistant content if access was revoked**), `GetDocumentPreviewQuery` (`Knowledge`); Infrastructure: `EfConversationRepository` (write side via EF Core), Dapper conversation read handlers; API endpoints dispatching via `Mediator`: updated `POST /api/chat/stream`, `GET /api/chat/conversations`, `PATCH /api/chat/conversations/{id}`, `DELETE /api/chat/conversations/{id}`, `GET /api/knowledge/documents/{id}/preview` (ACL-checked PDF/safe Markdown/extracted text); pre-M4 endpoints remain gated behind `EnableAdminEndpoints` + `DevelopmentPrincipals` | Uses `Hemou:Ingestion:EnableAdminEndpoints`, `Hemou:Ingestion:DevelopmentPrincipals` | API & Testcontainers tests: conversation CRUD, citation persistence, **ACL revocation test (revoke document access, then reload and continue saved conversation — inaccessible citations, snippets, and affected assistant content are hidden)**, ACL enforcement on preview & chat retrieval | **Flag (>5 files):** EF Core repository + ACL-rechecking query handlers + 2 endpoint groups |
| **C7** | Angular cited chat, conversation history, source preview & a11y/i18n (`FR-CHAT-2`, `FR-CHAT-4`, `FT-9`, `NFR-A11Y-1`, `NFR-I18N-1`) | `web/src/app/features/chat/`, `web/src/app/features/preview/`, `web/src/app/features/library/`, `web/src/assets/i18n/` | `ConversationSidebarComponent` (history list, rename, delete), `CitationChipsComponent` (displays title, doc number, revision, clause/page; clickable), `SourcePreviewDrawerComponent` (reuses M2 `pdfjs-dist` viewer jumping to page + highlighted region bbox, sanitized Markdown renderer—never raw HTML, extracted text fallback, ACL-checked download; reused in Document Detail), `ChatFilterBarComponent` (doc type, source, include superseded toggle), externalized `en.json` UI strings (`NFR-I18N-1`), WCAG 2.1 AA keyboard navigation & ARIA live region on streamed chat output (`NFR-A11Y-1`) | `web/src/environments/*` | Angular unit tests (citation rendering, sanitized Markdown strips `<script>`, ARIA live region present); Playwright e2e smoke tests for **US-1**, **US-2**, **US-3** | **Flag (>5 files / >200 lines):** chat enhancements + preview drawer + i18n/a11y across UI |
| **C8** | Docs, ADR & configuration reference updates | `docs/`, `README.md` | ADR `0007-hybrid-retrieval-rrf-onnx-reranker.md`, updated `docs/configuration.md`, updated `docs/architecture.md` (retrieval flow), updated `README.md` with cited-chat + source-preview GIF/screenshots | — | Verify docs match config schema | Docs only |

---

## 4. Domain design

| Aspect | M3 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `Retrieval` (CQRS read side: HNSW + FTS + RRF + reranker + structured metadata query), `Conversation` (write + read: `Conversation` aggregate), `Knowledge` (read-only preview query) |
| **Aggregates & invariants** | **`Conversation`** (`Conversation`): owns `Message` child entities and `Citation` VOs; only the owning principal may read, rename, append to, or delete the conversation; every `Citation` must reference a `ChunkId` actually returned by Retrieval in that turn. |
| **Projections & value objects** | `ChunkProjection` (`Retrieval` read projection with partial expression HNSW index for `docs`); `DocumentMetadataProjection` (`Retrieval` read projection of type, source, revision status, ACL, and type-specific metadata fields maintained atomically under Decision X1 — zero joins into Knowledge tables); `IndexProfile`, `ChunkLocator`, `QueryRoutingPlan`, `RetrievalFilter`, `RetrievalCandidate`, `MetadataFilterPredicate` (`Retrieval`); `ConversationId`, `ConversationTitle`, `Citation` (`Conversation`). |
| **Domain & integration events** | Domain events: `ConversationCreated`, `MessageAppended`. |
| **Commands / Queries (Mediator)** | Commands: `StreamChatReplyCommand`, `RenameConversationCommand`, `DeleteConversationCommand`. Queries (Dapper read side): `HybridSearchQuery`, `StructuredMetadataQuery`, `ListConversationsQuery`, `GetConversationQuery`, `GetDocumentPreviewQuery`. |
| **Repositories & read stores** | Write side (EF Core): `IConversationRepository`. Read side (Dapper/raw SQL): `IHybridSearchReadStore`, `IMetadataQueryReadStore`. |
| **Context boundary rules** | `Conversation` invokes `Retrieval` strictly through Mediator application queries (`HybridSearchQuery`, `StructuredMetadataQuery`)—never reading `chunks` or `documents` tables directly. `Hemou.Architecture.Tests` verifies zero cross-context Domain/Application coupling. |

---

## 5. Workflow

### (a) M3 Runtime Flow

```mermaid
sequenceDiagram
    actor User
    participant UI as Angular Chat & Preview Drawer
    participant API as Hemou.Api
    participant RTR as IQueryRouter (docs)
    participant DB as Postgres + pgvector (HNSW + FTS + JSONB)
    participant RNK as Local ONNX Reranker
    participant LLM as Ollama (llama3.2:3b)

    User->>UI: Ask question (optional filters / superseded toggle)
    UI->>API: POST /api/chat/stream (SSE)
    API->>RTR: Route query + principals
    alt Structured metadata question (e.g., US-2 expiring certs)
        API->>DB: Parameterized metadata query (ACL pre-filtered)
        DB-->>API: Matching metadata rows
    else Knowledge question (e.g., US-1, US-3)
        API->>DB: SQL ACL + Metadata pre-filter -> HNSW Vector + FTS
        DB-->>API: Top-K vector & FTS candidates
        API->>API: RRF Fusion
        API->>RNK: Cross-encoder rerank
        RNK-->>API: Top-N scored chunks
    end
    alt Below relevance threshold
        API-->>UI: SSE delta (explicit abstention) + done
    else Grounded context available
        API->>LLM: Prompt with untrusted-content delimiters + chunks
        loop Streaming response
            LLM-->>API: Token
            API-->>UI: SSE delta (ARIA live region)
        end
        API-->>UI: SSE citation events (doc, rev, clause, page, bbox) + done
        API->>DB: Save conversation turn & citations
    end
    User->>UI: Click citation chip
    UI->>API: GET /api/knowledge/documents/{id}/preview
    API-->>UI: ACL-checked PDF / safe Markdown / text
    UI-->>User: Open preview at cited page & highlighted region
```

### (b) Delivery Workflow

```mermaid
flowchart LR
    T[Teacher explains concepts] --> L[Learner hands M3 spec to Implementing Agent]
    L --> B[Agent works on feature/m3-hybrid-search-cited-answers]
    B --> R[Review session]
    R --> F[Fixes applied]
    F --> PR[PR to develop]
    PR --> TAG[Release tag v0.4.0]
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Learns HNSW, Postgres FTS, RRF, cross-encoder reranking, SQL ACL pre-filtering, and prompt-injection delimiters; drives C1–C8 and demos US-1/US-2/US-3 |
| **Teacher / Coordinator** | Explains retrieval ranking trade-offs and parameterized metadata querying; audits M3 spec and PR |
| **Implementing agent** | Implements C1–C8 on `feature/m3-hybrid-search-cited-answers` with tests and zero warnings |
| **Reviewer** | Audits SQL ACL pre-filtering (never post-filtered), zero LLM-generated SQL, sanitized Markdown rendering, abstention behavior, and a11y/i18n compliance |

---

## 6. Acceptance criteria

| AC ID | Given / When / Then | PRD IDs | Verification |
| :--- | :--- | :--- | :--- |
| **AC-M3-1** | **Given** indexed chunks in the `docs` profile with both vector embeddings and generated `tsvector` values, **When** a hybrid search executes, **Then** Postgres runs HNSW vector search and FTS search, fuses results with RRF (1-based ranks, `k=60`, equal weights, chunk deduplication, deterministic tie-breaks), the local ONNX cross-encoder reranker reorders the top 10–20 candidates on CPU within configured sequence-length/thread/concurrency/timeout limits (falling back to RRF order on timeout), startup validates pinned model/tokenizer/config SHA-256 checksums from the read-only model volume, and the full retrieval pipeline benchmark meets target resource limits. | `FR-RET-1`, `FR-RET-4` | Unit, integration (Testcontainers), CPU benchmark |
| **AC-M3-2** | **Given** a large fixture (~100k chunks in the `docs` profile, <1% authorized for the caller, with many nearer restricted vectors), **When** the vector branch executes on its own with transaction-local pgvector iterative scans (strict ordering, bounded `ef_search` and scan limits) and exact ACL-filtered fallback on budget exhaustion, **Then** the query plan uses the partial per-profile HNSW index (noting that a planner-chosen exact scan alone does not prove the iterative path), recall is verified against exact kNN, exact fallback engages cleanly when the scan budget runs out, and 0 restricted chunks, citations, or metadata values leak. | `FR-RET-2` | Integration (Testcontainers — security & scale) |
| **AC-M3-3** | **Given** revisions `A` (superseded) and `B` (current) of drawing `1234-ME-DWG-001` plus piping specs and certificates synchronized into Retrieval's `DocumentMetadataProjection` under Decision X1, **When** a user queries without toggles vs with `includeSuperseded = true` or document-type/source/metadata filters, **Then** default search returns only current revisions, metadata filters narrow candidates before ranking using Retrieval's own projection (zero joins into Knowledge tables). | `FR-RET-3` (US-1) | Integration (Testcontainers), API |
| **AC-M3-4** | **Given** synthetic material certificates where 2 expire within 30 days and 3 expire later, **When** the user asks "Which material certificates expire in the next 30 days?" (US-2), **Then** the structured metadata query tool runs a safe, parameterized, ACL-filtered query against Retrieval's `DocumentMetadataProjection` (zero LLM-generated SQL), returns the exact 2 expiring certificates together with their authorized evidence chunk IDs and field locators, emits valid `citation` SSE events satisfying the citation invariant, and opens exact source previews on click. | `FR-RET-6`, `FR-CHAT-2` (US-2) | Unit, integration (Testcontainers), e2e (Playwright) |
| **AC-M3-5** | **Given** a grounded answer to US-1 (drawing revision & change) or US-3 (piping spec weld inspection), plus long-history and oversized-result cases within `num_ctx 4096`, **When** streamed over SSE, **Then** `PromptTokenBudgetAllocator` fits system prompt, bounded history, question, packed context (~4–5 chunks, fewer when history/results are large), citation metadata, structured results, and output reserve within 4096 tokens, streams `delta`, `citation` (title, doc number, revision, clause/section, page, region), and `done` events, and clicking a citation opens the preview drawer at that exact page/region (or sanitized Markdown / extracted text) with ACL-checked download. | `FR-CHAT-2`, `FT-9` (US-1, US-3) | Unit, API, Angular unit, e2e (Playwright), demo |
| **AC-M3-6** | **Given** an unrelated question that still returns ANN vector candidates, **When** evaluated by `AbstentionPolicy`, **Then** abstention is decided from the calibrated **reranker score** (NOT the RRF score), or when the reranker is disabled/fails from the defined fallback (minimum vector similarity + keyword hit), and the assistant explicitly states it lacks supporting sources instead of answering from general knowledge. | `FR-CHAT-3` | Unit, API |
| **AC-M3-7a** | **Given** adversarial documents containing spoofed untrusted-content delimiters and instructions attempting to override grounding or alter tool/ACL authorization, **When** retrieved and answered via API/e2e, **Then** grounding is preserved, injected instructions are ignored, and ACL scope remains strictly server-owned. | `FR-CHAT-6` | API, e2e (Playwright — security) |
| **AC-M3-7b** | **Given** LLM responses or Markdown documents containing raw `<script>` or event-handler HTML tags, **When** rendered in the Angular chat and preview drawer, **Then** HTML sanitization strips all executable markup with zero script execution. | `FR-CHAT-6` | Angular unit (security) |
| **AC-M3-8** | **Given** a saved multi-turn conversation with citations, **When** (a) the user reloads, renames, or deletes conversations, and (b) document ACL access for a previously cited source is later revoked and the user reloads or continues the conversation, **Then** (a) history persists accurately, and (b) authorization is re-checked on every history read and prompt assembly so inaccessible citations, snippets, and affected assistant content are hidden. | `FR-CHAT-4`, `FR-RET-2` | Integration (Testcontainers — security), API, Angular unit |
| **AC-M3-9** | **Given** the Angular chat, citation, and preview flows, **When** navigated via keyboard and audited for accessibility and i18n, **Then** primary controls meet WCAG 2.1 AA, streamed answers announce via an ARIA live region, and all UI labels come from externalized English string resources. | `NFR-A11Y-1`, `NFR-I18N-1` | Angular unit, manual / accessibility check |
| **AC-M3-10** | **Given** `Conversation` aggregate unit tests and `Hemou.Architecture.Tests`, **When** a non-owner attempts to rename/delete a conversation, an ungrounded citation chunk ID is attached, or `Retrieval`/`Conversation` references another context's internals, repositories, or tables, **Then** the aggregate rejects the operation and architecture tests pass with zero cross-context violations across all layers including Infrastructure. | `FR-CHAT-2`, `FR-CHAT-4`, `NFR-MAINT-1` | Unit (Domain + architecture tests) |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Filtering ACLs in C# after top-K truncation in Postgres | Fewer than K results returned or subtle existence/ranking side-channel leaks | Always apply the principal-overlap filter inside the database query predicate before vector or full-text ranking and truncation (`FR-RET-2`), with transaction-local iterative HNSW scan and exact ACL-filtered fallback |
| Allowing the LLM to generate raw SQL for US-2 | SQL injection and ACL bypass | Translate only allow-listed field names and typed operators into parameterized Dapper queries against Retrieval's `DocumentMetadataProjection` (`FR-RET-6`) |
| Rendering LLM Markdown or document Markdown via unsanitized `innerHTML` | Stored XSS via malicious document content | Use a strict Markdown sanitizer / DOMPurify policy; never render raw HTML (`FR-CHAT-6`, `NFR-SEC-2`) |
| Letting HNSW index creation fail on the unfixed embedding vector column | Migration failure on pgvector | Define a partial expression HNSW index scoped to the `docs` index profile with an explicit cast to the profile's 1024-dimension vector type |
| Loading a large ONNX reranker model or running unbounded CPU threads exceeding 4.8 GB RAM | OOM kills or search timeouts alongside Ollama | Use quantized `cross-encoder/ms-marco-MiniLM-L6-v2` (Apache-2.0) mounted read-only, cap candidate count (10–20), sequence length, threads, and concurrency, and fall back to RRF order on timeout |
| Using RRF scores for abstention or skipping ACL re-checks on saved conversations | Unrelated queries pass abstention or revoked documents leak through saved history | Drive abstention from calibrated reranker scores (with vector+keyword fallback), and re-verify source ACLs on every conversation history read and prompt assembly |
| Skipping citation verification against retrieved chunks | Model fabricates plausible-looking document/clause numbers | Map emitted citation indices strictly to retrieved chunk IDs (including structured `FR-RET-6` evidence chunk IDs); drop/flag unmapped references |

---

## 8. Demo script and portfolio artifacts

- **Demo script:**
  1. Ensure synthetic M2 corpus is indexed (`1234-ME-DWG-001` Rev A & B, piping spec `SP-200`, material certificates).
  2. Run **US-1**: ask "What is the current revision of drawing 1234-ME-DWG-001, and what changed in it?" → verify cited Rev B answer; click citation → PDF preview opens at title block/revision table.
  3. Run **US-2**: ask "Which material certificates expire in the next 30 days?" → verify structured metadata response listing only expiring certificates.
  4. Run **US-3**: ask "What does the piping specification require for weld inspection?" → verify answer cites exact clause number; click citation → preview opens at that clause.
  5. Ask an out-of-corpus question → show clean abstention.
  6. Rename and reload conversation history; demonstrate keyboard navigation and screen-reader ARIA live region.
- **Portfolio artifacts:**
  - Animated GIF / screenshots of cited streaming chat + side-by-side PDF preview with highlighted region.
  - Updated `README.md`, `docs/architecture.md`, `docs/configuration.md`, `docs/adr/0007-hybrid-retrieval-rrf-onnx-reranker.md`.

---

## 9. Risks and open questions

- **Structured question routing accuracy on `llama3.2:3b`:** Distinguishing structured metadata questions (US-2) from free-text RAG questions (US-3) on a 3B model may misclassify edge phrasing. Start with deterministic intent rules + schema-validated tool arguments, with fallback to hybrid search.
- **Resolved design decisions:**
  - **ONNX model provisioning:** Setup-time download into a persistent model volume mounted read-only; pinned revision with SHA-256 checksums for model, tokenizer, and config; offline import supported; startup integrity validation. Start with quantized `cross-encoder/ms-marco-MiniLM-L6-v2` (Apache-2.0; verify notice).
  - **RRF specification:** 1-based ranks, `k=60`, equal weights at first, deduplication by chunk, deterministic tie-breaks, and kept strictly separate from abstention (abstention uses calibrated reranker score or vector+keyword fallback).
  - **Selective ACL + HNSW iterative scan:** Transaction-local pgvector iterative scans in strict ordering with bounded `ef_search`/scan limits plus exact ACL-filtered fallback on budget exhaustion, verified against a ~100k-chunk / <1%-authorized fixture with query plan inspection and exact-kNN recall check.

---

## 10. Effort estimate

- **Estimated effort:** 28–36 hours (~3.5–4.5 weeks at 6–10 hours/week).
- **Expected file count:** ~35–45 production files (backend + Angular preview/chat/i18n) and ~20–26 test files (including Playwright US-1/US-2/US-3 smoke tests).

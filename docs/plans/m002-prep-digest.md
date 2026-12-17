# M2 Prep Digest — Document Intelligence (`v0.3.0`)

**Spec:** `docs/milestones/M002-document-intelligence.md` | **Domain Model:** `docs/domain-model.md`
**Branch:** `feature/m2-document-intelligence` (branched from verified M1 HEAD)
**Primary PRD IDs (12):** `FR-DI-1`..`FR-DI-9`, `FR-LIB-2`, `PG-3`, `QA-3`
**Extensions:** `FR-ING-5` (`NeedsReview`), `FR-ING-6` (type chunkers + metadata in embedding text), `FR-LIB-1` (type/revision/metadata filters), `FT-4` (preserve human corrections; classifier/extractor version bump)
**User Stories:** **US-4** ("Show all drawings for pump skid P-101") + metadata/clauses/revisions enabling US-1..3

---

## 1. Exact M1 Seams Already Built (Reuse Directly)

| Layer | Existing M1 Files / Interfaces to Extend or Implement |
| :--- | :--- |
| **SharedKernel** | `AggregateRoot`, `Entity`, `AccessControlList`, `Principal`, `Result<T>`, `IDomainEvent` (`src/Hemou.SharedKernel/`) |
| **Domain (`Knowledge`)** | `Document` (`src/Hemou.Domain/Knowledge/Document.cs`), `IDocumentRepository`, `DocumentStatus`, `ProcessingLevel`; `Parsing/{ParsedDocument, ParsedBlock, ParsedBlockKind, BlockLocator, PageLayout, WordBoundingBox}`; `Chunking/{IDocumentClassifier, GenericDocumentClassifier, IDocumentChunker, IChunkerRegistry, ChunkDraft, ChunkingBudget, ITokenCounter}` |
| **Application (`Knowledge`)** | `IngestDocumentService` (`src/Hemou.Application/Knowledge/IngestDocumentService.cs`), `Queries/{ListDocumentsQuery, GetDocumentDetailQuery, DocumentSummaryDto, DocumentDetailDto}`, `Common/{IUnitOfWork, ITransactionalCommand, IValidatableCommand}` |
| **Application (`Retrieval` public port)** | `IRetrievalProjectionWriter`, `ChunkProjectionInput`, `ChunkLocatorDto`, `IIndexProfileProvider`, `IBatchEmbeddingService` (`src/Hemou.Application/Retrieval/Contracts/`) |
| **Infrastructure (`Persistence`)** | `HemouWriteDbContext`, `EfCoreUnitOfWork`, `DbSession`, `Migrations/0001_initial_schema.sql`, `0002_ingestion_job_lease_token.sql` (next migration: `0003_...sql`) |
| **Infrastructure (`Knowledge`)** | `Chunking/{ChunkerRegistry, StructureAwareChunker}`, `Ingestion/{DocumentEntityConfiguration, EfDocumentRepository, IngestionWorker}`, `Queries/{ListDocumentsHandler, GetDocumentDetailHandler}` |
| **Infrastructure (`Retrieval`)** | `PostgresRetrievalProjectionWriter` (same-UoW Postgres projection writer under Decision X1) |
| **Api** | `Endpoints/{KnowledgeEndpoints, IngestionEndpoints, HealthEndpoints}` (all gated behind `Hemou:Ingestion:EnableAdminEndpoints` + `DevelopmentPrincipals` pre-M4) |
| **Frontend (`web/`)** | `web/src/app/features/library/` (document library & jobs components from M1 C9) |

---

## 2. Recommended 3-Phase Split for Optimized Plan A (≤4 Opus Turns)

| Phase | Spec Commits | Scope & Core Deliverables | Key Gate Checks |
| :---: | :---: | :--- | :--- |
| **Phase A** | **C1, C2, C3** | Synthetic corpus generator (`tools/Hemou.CorpusGenerator/`, PdfPig document builder — permissive license only, ≥2 title block templates incl. P-101 + rev A/B/C, spec SP-200, EN 10204 3.1 certs, manifest); DbUp migration `0003` (`extracted_fields`, `revision_groups`, `review_items`, doc/chunk cols + indexes); data-driven `DocumentTypeRegistry` + `FieldSchemaDefinition` (with `isPersonalData`) + `TitleBlockTemplate` | `dotnet build -warnaserror`, `Hemou.Architecture.Tests`, Testcontainers migration test, corpus generator determinism test, license check |
| **Phase B** | **C4, C5, C6** | Cheapest-first `LayeredDocumentClassifier` (rules → features → strict-JSON LLM fallback: char cap, temp 0, timeout, unavailable → `NeedsReview`); layered `IMetadataExtractor` (zone template → label-by-position → validators → verbatim-grounded LLM fallback) + **`MetadataAccuracyBenchmark` ≥95% test gate**; `RevisionGroup` aggregate (`CurrentDocumentId` single source of truth) + `RevisionComparator` (numeric, alpha `AA > Z`, prefix schemes; unknown → `NeedsReview`) + Postgres advisory lock on identity key; `DrawingChunker` (card + notes + BOM + revision-table chunks), `SpecificationClauseChunker`, `CertificateChunker` (all with metadata in embedding text); **same-UoW** `IRetrievalProjectionWriter` sync (Decision X1) | `MetadataAccuracyBenchmark` ≥95%, LLM hallucination rejection test, concurrent revision advisory-lock Testcontainers test, X1 rollback/crash atomicity test, `FR-DI-9` ACL-immutability test |
| **Phase C** | **C7, C8, C9 + assumptions** | `ReviewItem` aggregate (`SingleResolution` invariant), `SubmitReviewDecisionCommand` (unconditional atomic single-doc re-chunk/re-embed in same UoW + survives re-process), ACL-enforced dev-gated APIs (`/api/review/items`, `/decision`, extended `/documents`, `/{id}`, `/{id}/chunks` — mixed-ACL incl. hidden current revision); Angular `DocumentDetailComponent`, library metadata/type/revision filters, `ReviewQueueComponent` with client-side **`pdfjs-dist`** (Apache-2.0) + normalized bbox overlay + Playwright US-4 e2e smoke test; ADR `0006`, `docs/configuration.md`, `README.md`, `docs/assumptions-and-decisions.md` | Full `dotnet test`, `Hemou.Architecture.Tests`, mixed-ACL security tests, `ng test` + `ng build`, Playwright US-4 smoke test |

---

## 3. Critical Pitfalls & Non-Negotiables (Opus Risk Checklist)

1. **Decision X1 atomicity:** `revision_groups.current_document_id` (single source of truth), `documents.is_current_revision`, and Retrieval `chunks.{is_current_revision, document_type}` MUST commit/rollback in ONE UoW via `IRetrievalProjectionWriter` (NOT post-commit events), serialized by a Postgres advisory lock on revision identity key.
2. **Unconditional rebuild on correction:** An accepted human correction ALWAYS triggers atomic single-document re-chunk & re-embed inside the same UoW, and subsequent re-processing NEVER overwrites `is_human_corrected = true` fields.
3. **Verbatim LLM grounding:** LLM fallback must cap input chars, use temperature `0`, enforce timeout, route unavailable/errors to `NeedsReview` (never `Failed`), and **reject any extracted value not appearing word-for-word in the region text**.
4. **Pre-M4 ACL enforcement:** `EnableAdminEndpoints` controls route mapping (404 when off); `DevelopmentPrincipals` controls document-level access on review queue reads/decisions, chunk reads, and **every revision-history entry** (including hiding a restricted current revision).
5. **ACL isolation (`FR-DI-9`):** Extracted metadata (even "public"/"admin" text) NEVER mutates document or chunk ACLs.
6. **Permissive licenses only:** Corpus generator uses PdfPig builder (Apache-2.0); UI preview uses `pdfjs-dist` (Apache-2.0). No commercial/AGPL libraries.
7. **Target ACs (11):** `AC-M2-1` through `AC-M2-11` (all mapped in `M002-document-intelligence.md` §6).

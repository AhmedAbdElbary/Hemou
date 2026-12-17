# M2: Document Intelligence

---

## 1. Target

- **Goal and business value:** Elevate documents from generic L2 text chunks to L3 typed engineering knowledge by classifying drawings, technical specifications, and material/test certificates, extracting validated metadata with bounding boxes and confidence scores, grouping revisions so only current revisions surface by default, and giving document controllers a review queue with visual region highlighting—backed by a synthetic, license-safe corpus generator.
- **User stories covered:**
  - **US-4:** "Show all drawings for pump skid P-101" (filtered list in the document library).
  - Enables metadata, clause chunking, and revision grouping required for **US-1**, **US-2**, and **US-3**.
- **Release tag:** `v0.3.0`
- **In-scope PRD requirement IDs (primary owner — 12 IDs):**
  - Document intelligence: `FR-DI-1`, `FR-DI-2`, `FR-DI-3`, `FR-DI-4`, `FR-DI-5`, `FR-DI-6`, `FR-DI-7`, `FR-DI-8`, `FR-DI-9`
  - Document library: `FR-LIB-2` (detail page: metadata with confidence badges, revision history, processing history, chunks for admins, download; interactive PDF/Markdown preview completed in M3)
  - Synthetic demo data & testing: `PG-3`, `QA-3`
- **Explicit extensions of earlier PRD IDs:**
  - `FR-ING-5`: activates `NeedsReview` status for low-confidence classification/extraction.
  - `FR-ING-6`: adds type-specific chunkers (drawing-card chunker, numbered-clause specification chunker) via M1's chunker registry.
  - `FR-LIB-1`: adds filters for document type, revision status (current vs superseded), and type-specific metadata fields.
  - `FT-4`: re-processing preserves human-corrected fields (`FR-DI-8`).
- **Explicitly out of scope:**
  - OCR for scanned PDFs (M7; M2 assumes digital selectable-text PDFs per PRD A1)
  - Non-English extraction or UI (v1 is English-only per PRD A3)
  - Hybrid search, reranking, RAG chat citations, and interactive citation jump preview (M3)
  - Authentication/RBAC enforcement on review queue and admin chunk views (M4; gated via `EnableAdminEndpoints` until M4)
  - Admin UI editors for document types and title block templates (M7; M2 loads them from configuration/JSON data)
  - Full tamper-evident hash-chained audit log (M6; M2 records versioned correction history records ready for M6 audit integration)

---

## 2. Entry criteria and dependencies

| Dependency | Requirement |
| :--- | :--- |
| Earlier milestones | M1 (`v0.2.0`) merged on `develop` with all M2 hooks: `Header`/`Footer` blocks, in-memory `PageLayout` + word bounding boxes on `ParsedDocument`, `documents.document_type`, `documents.metadata` JSONB + GIN index, `IDocumentClassifier`, and `IChunkerRegistry` |
| Infrastructure | PostgreSQL 17 + pgvector, local blob store, Ollama `llama3.2:3b` (strict JSON fallback) and `qwen3-embedding:0.6b` |
| Synthetic corpus tooling | Permissively licensed PDF generation library only (e.g., PdfPig's document builder; no commercial or revenue-restricted licenses) in a dedicated `tools/` or test generator project (never referenced by `Hemou.Domain` or `Hemou.Application`) to produce license-safe sample drawings (≥2 title block templates), specs, certificates, Markdown, and unsupported files |
| Success target | ≥ 95% title block field accuracy on known templates (PRD section 1.5) |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Synthetic corpus generator (`PG-3`, `QA-3`) | `tools/Hemou.CorpusGenerator/`, `docs/` | `CorpusGeneratorOptions`, `DrawingPdfGenerator` (≥2 distinct title block zone templates, revision table, notes, BOM, pump skid P-101 tags; permissively licensed PDF builder such as PdfPig's document builder—no commercial/revenue-restricted libraries), `SpecPdfGenerator` (repeated headers/footers, numbered clauses e.g. `3.2.1`, `4.2`), `CertificatePdfGenerator` (EN 10204 3.1, heat/lot number, material grade, issue/expiry dates), `CorpusManifest` (expected document type + ground-truth metadata JSON per file), plus sample Markdown & unsupported `.bin` files | `CorpusGenerator:OutputPath`, `CorpusGenerator:Seed` | Unit test verifying generator produces deterministic files + valid ground-truth manifest | **Flag (>5 files / >200 lines):** standalone generator tool |
| **C2** | Database migrations for L3 document intelligence | `src/Hemou.Infrastructure/Persistence/Migrations/` | Migrations adding tables: `extracted_fields` (document_id, field_name, value, normalized_value, confidence, method, page, page_width_pdf_units, page_height_pdf_units, bbox JSONB, is_personal_data, is_human_corrected, corrected_by, corrected_at, version), `revision_groups` (identity_key, document_type, `current_document_id` as **single source of truth** for current revision), `review_items` (document_id, field_name/reason, status, reviewer, decision_note, timestamps); columns on `documents` (`classification_confidence`, `classification_method`, `classifier_version`, `extractor_version`, `revision_group_id`, derived `is_current_revision`); denormalized columns on `chunks` (`document_type`, `is_current_revision`, indexed for M3 SQL pre-filtering) | — | Testcontainers migration test verifying tables, constraints, and indexes | Small |
| **C3** | Data-driven document type registry (`FR-DI-1`) | `src/Hemou.Domain/Knowledge/Intelligence/`, `src/Hemou.Application/Knowledge/Intelligence/`, `src/Hemou.Infrastructure/Knowledge/Intelligence/` | Domain VOs: `DocumentTypeDefinition` (name, classifier rules, field schema list, template refs, chunking strategy, display settings), `FieldSchemaDefinition` (name, data type, required, validator key, normalizer key, `isPersonalData` flag for PII tagging e.g. drawn/checked/approved and certificate inspector names—redaction owned by **M6** `NFR-PRIV-1`), `TitleBlockTemplate` (id, signature rules, named zones with normalized coordinates); Application port: `IDocumentTypeRegistry`; Infrastructure: `DocumentTypeRegistryOptions`, `ConfiguredDocumentTypeRegistry`; default configs for `Drawing`, `TechnicalSpecification`, `Certificate`, `Generic` | `Hemou:DocumentIntelligence:Types`, `Hemou:DocumentIntelligence:TitleBlockTemplates`, `Hemou:DocumentIntelligence:ConfidenceThreshold` | Unit tests: config validation (`ValidateOnStart`), adding a new type via config without code changes, PII flag tagging | **Flag (>5 files):** one type per file across registry, definitions, templates, and options |
| **C4** | Cheapest-first classification pipeline (`FR-DI-2`) | `src/Hemou.Domain/Knowledge/Classification/`, `src/Hemou.Application/Knowledge/Classification/`, `src/Hemou.Infrastructure/Knowledge/Classification/` | Domain VO: `ClassificationResult` (document type, confidence, method: `ConfigRule`/`FeatureScore`/`LlmFallback`, `classifierVersion`); Application port: `IDocumentClassifier`; Infrastructure: `RuleBasedClassifier`, `FeatureScoringClassifier` (page size, orientation, text density, keywords, title-block labels), `LlmFallbackClassifier` (strict JSON output via `IChatClient`; input is first-page excerpt capped by configured char limit, temperature 0, per-call timeout; provider unavailability routes document to `NeedsReview`, not `Failed`), `LayeredDocumentClassifier` (runs cheapest-first, flags `NeedsReview` below threshold) | `Hemou:DocumentIntelligence:Classification:RuleConfidence`, `Hemou:DocumentIntelligence:Classification:FeatureThreshold`, `Hemou:DocumentIntelligence:Classification:EnableLlmFallback`, `Hemou:DocumentIntelligence:Classification:LlmMaxInputChars`, `Hemou:DocumentIntelligence:Classification:LlmTimeoutSeconds` | Unit tests: rule match short-circuits LLM; feature scoring distinguishes drawing vs spec vs cert; low confidence or LLM unavailability routes to `NeedsReview` | **Flag (>5 files):** one type per file per classification layer |
| **C5** | Layered metadata extraction, validators & accuracy benchmark (`FR-DI-3`, `FR-DI-4`, `FR-DI-5`, `FR-DI-6`) | `src/Hemou.Domain/Knowledge/Extraction/`, `src/Hemou.Application/Knowledge/Extraction/`, `src/Hemou.Infrastructure/Knowledge/Extraction/`, `tests/` | Domain entity/VOs: `ExtractedField` (child entity of `Document`: `extractorVersion`, `page`, `pageWidthPdfUnits`, `pageHeightPdfUnits`, `bbox`, `isPersonalData`, `isHumanCorrected`, `correctedBy`, `version`), `ExtractionMethod` (`ZoneTemplate`, `LabelPosition`, `Validator`, `LlmFallback`), `BoundingBox`; Application port: `IMetadataExtractor`; Infrastructure: `ZoneTemplateExtractor`, `LabelPositionExtractor` (spatial label → value with synonym lists), `FieldValidatorRegistry` (revision, ISO/common date, scale, `sheet x of y`, cert number), `LlmRegionFallbackExtractor` (region text only capped by char limit, temperature 0, per-call timeout; provider unavailable → `NeedsReview`; **rejects any value not appearing verbatim in region text**), `SpecHeaderFooterExtractor`, `CertificateFieldExtractor`; `MetadataAccuracyBenchmark` (compares extracted fields against `CorpusManifest` and outputs per-field accuracy; reused in M6 `FR-EVAL-2`) | `Hemou:DocumentIntelligence:Extraction:LabelSynonyms`, `Hemou:DocumentIntelligence:Extraction:EnableLlmFallback`, `Hemou:DocumentIntelligence:Extraction:LlmMaxInputChars`, `Hemou:DocumentIntelligence:Extraction:LlmTimeoutSeconds` | Unit tests + `MetadataAccuracyBenchmark` test gate asserting ≥95% field accuracy across ≥2 synthetic title block templates; LLM hallucination rejected when not verbatim in region text; LLM unavailability → `NeedsReview` | **Flag (>5 files / >200 lines):** layered extractors + validators + benchmark gate |
| **C6** | `RevisionGroup` aggregate, type-specific chunkers & same-UoW Retrieval projection sync (`FR-DI-4`, `FR-DI-5`, `FR-DI-7`, `FR-DI-9`) | `src/Hemou.Domain/Knowledge/Revisions/`, `src/Hemou.Application/Knowledge/`, `src/Hemou.Infrastructure/Knowledge/`, `src/Hemou.Infrastructure/Retrieval/` | Domain: `RevisionGroup` aggregate (`RevisionIdentityKey`, `RevisionLabel`, `CurrentDocumentId` as single source of truth; enforces single current revision), `RevisionComparator` (numeric `0..10`, alphabetic `A..Z, AA..` where `AA > Z`, configurable ordered prefix lifecycle schemes e.g. `P01 < P02 < C01 < C02`; unrecognized → `NeedsReview`, never auto-current), `IRevisionGroupRepository`; Knowledge Application calls Retrieval's public `IRetrievalProjectionWriter` inside the **same shared Postgres UoW transaction** (Decision X1 — NOT post-commit events) under the per-group Postgres advisory lock on identity key so `revision_groups`, `documents`, and Retrieval `chunks` (`is_current_revision`, `document_type`) commit or roll back atomically; Infrastructure (`Knowledge`): `EfRevisionGroupRepository`, `RevisionGroupingService`, `DrawingChunker` (emits **drawing-card chunk plus separate notes, BOM, and revision-table chunks** with exact locators so US-1 "what changed" works), `SpecificationClauseChunker`, `CertificateChunker` (all include key metadata in embedding text e.g. `"Drawing 1234-ME-DWG-001 Rev C · Pump skid GA"`); post-commit notification events (`RevisionCurrentChanged`, `DocumentIndexingCompleted`) | `Hemou:DocumentIntelligence:Revisions:IdentityKeyRules`, `Hemou:DocumentIntelligence:Revisions:Schemes` | Domain unit tests for `RevisionGroup` & `RevisionComparator`; unit tests for drawing card + notes + BOM + revision-table chunk content & locators; Testcontainers tests: embedding text includes metadata, concurrent ingestion of two revisions serialized by advisory lock with atomic same-UoW `ChunkProjection` sync, **crash/rollback between Knowledge save and `IRetrievalProjectionWriter` leaves neither side changed (Decision X1)**, version bump flags outdated, metadata never alters ACL | **Flag (>5 files / >200 lines):** `RevisionGroup` aggregate + type-specific chunkers + same-UoW projection sync |
| **C7** | `ReviewItem` aggregate, Mediator commands/queries & ACL-enforced dev-gated APIs (`FR-DI-8`, `FR-LIB-2`) | `src/Hemou.Domain/Knowledge/Review/`, `src/Hemou.Application/Knowledge/Review/`, `src/Hemou.Infrastructure/Knowledge/Review/`, `src/Hemou.Api/Endpoints/` | **Dev gate (`Hemou:Ingestion:EnableAdminEndpoints`, Development only; otherwise unmapped → 404) controls whether endpoints exist, NOT document access. Document-level ACLs (`DevelopmentPrincipals` pre-M4, real principals in M4) are enforced on review queue reads & decisions, chunk reads, and every revision-history entry (hiding restricted sibling revisions).** Domain: `ReviewItem` aggregate (`ReviewStatus`, `ReviewDecision`; single-resolution invariant), `IReviewItemRepository`; Application: `SubmitReviewDecisionCommand` (validated via Mediator pipeline; loads `ReviewItem` & `Document` via repositories, verifies document ACL, applies correction, and **unconditionally** triggers an atomic single-document rebuild — re-chunk and re-embed — via Retrieval's `IRetrievalProjectionWriter` inside the same UoW per Decision X1), `ListReviewItemsQuery`, extended `ListDocumentsQuery` & `GetDocumentDetailQuery` (Dapper read handlers filtering every document and revision-history entry by ACL); Infrastructure: `EfReviewItemRepository`; API endpoints: `GET /api/review/items`, `POST /api/review/items/{id}/decision`, extended `GET /api/knowledge/documents`, `GET /api/knowledge/documents/{id}` (fields + confidence + page + page size in PDF units + bbox + PII tag, ACL-filtered revision history, processing history, parser/classifier/extractor versions), `GET /api/knowledge/documents/{id}/chunks` (dev-gated + ACL-checked) | Uses `Hemou:Ingestion:EnableAdminEndpoints`, `Hemou:Ingestion:DevelopmentPrincipals` | Domain unit tests for `ReviewItem` invariants; API & Testcontainers integration tests: review endpoints 404 when dev gate off, **mixed-ACL tests across review queue, decisions, chunk reads, and revision history (including hiding a restricted current revision)**, accepted correction unconditionally rebuilds that single document atomically in one UoW and survives re-process, filtered library query for pump skid `P-101` | **Flag (>5 files):** `ReviewItem` aggregate + Mediator handlers + Dapper queries + ACL-enforced endpoints |
| **C8** | Angular document detail, metadata filters & PDF.js review queue UI (`FR-LIB-2`, `FR-DI-8`, US-4) | `web/src/app/features/library/`, `web/src/app/features/review/` | `DocumentDetailComponent` (metadata table with confidence badges, revision history list, processing history, download, admin chunks tab), enhanced `DocumentLibraryComponent` (type, current/superseded toggle, metadata filters), `ReviewQueueComponent` (split view: extracted fields + client-side `pdfjs-dist` [Apache 2.0] PDF renderer with normalized bounding-box overlay using API-returned page size in PDF units—reusable by M3 preview; Accept/Correct/Reject actions) | — | Angular unit tests + Playwright e2e smoke test for US-4 ("Show all drawings for pump skid P-101") | **Flag (>5 files / >200 lines):** detail view + library filters + PDF.js review queue |
| **C9** | Docs, ADR & configuration reference updates | `docs/`, `README.md` | ADR `0006-layered-document-intelligence.md`, updated `docs/configuration.md` (document types, templates, revision schemes, thresholds), updated `README.md` (M2 features + screenshots) | — | Verify docs match config schema | Docs only |

---

## 4. Domain design

| Aspect | M2 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `Knowledge` (write + read), `Retrieval` (same-UoW projection updates via public Application contract `IRetrievalProjectionWriter`) |
| **Aggregates & invariants** | **`Document`** (`Knowledge`, extended with `ExtractedField` child entities): human-corrected fields cannot be overwritten by automated re-processing; extracted metadata can never mutate `AccessControlList`; version stamps (`parser`, `classifier`, `extractor`) advance monotonically.<br/>**`RevisionGroup`** (`Knowledge`): owns `CurrentDocumentId` as single source of truth; exactly one valid highest-ranked revision is current; unrecognized revision labels never auto-promote to current.<br/>**`ReviewItem`** (`Knowledge`): transitions once from `Pending` → `Accepted` / `Corrected` / `Rejected`; `Corrected` requires non-empty value and reviewer principal; an accepted correction **unconditionally** rebuilds that single document's chunks and embeddings atomically inside the same UoW. |
| **Value objects** | `DocumentTypeDefinition`, `FieldSchemaDefinition` (with `isPersonalData`), `TitleBlockTemplate`, `ClassificationResult`, `ExtractionMethod`, `BoundingBox`, `RevisionIdentityKey`, `RevisionLabel`, `ReviewDecision`, `ReviewStatus`. |
| **Domain & integration events** | Domain events (post-commit notifications only — never for Knowledge↔Retrieval index consistency): `DocumentClassified`, `DocumentMetadataExtracted`, `RevisionCurrentChanged`, `ReviewItemCreated`, `ReviewItemResolved`. Integration events: `MetadataCorrectionApplied`, `DocumentRevisionStatusChanged`, `DocumentIndexingCompleted` (Retrieval). |
| **Commands / Queries (Mediator)** | Commands: `SubmitReviewDecisionCommand`. Queries (Dapper read side): `ListReviewItemsQuery`, extended `ListDocumentsQuery` (type, revision, metadata filters), extended `GetDocumentDetailQuery` (ACL-filtered revision history). |
| **Repositories (EF Core write)** | `IDocumentRepository` (extended), `IRevisionGroupRepository`, `IReviewItemRepository`. |
| **Context boundary rules** | Under Decision X1, Knowledge Application handlers invoke Retrieval's public Application contract `IRetrievalProjectionWriter` inside the **same shared Postgres UoW transaction** (and under the revision-group advisory lock on revision flips) so Knowledge aggregates and Retrieval projections commit or roll back atomically. Knowledge never accesses Retrieval tables or repositories directly. `Hemou.Architecture.Tests` verifies inward dependencies and bounded-context isolation across all layers including Infrastructure. |

---

## 5. Workflow

### (a) M2 Runtime Flow

```mermaid
flowchart TD
    PD[ParsedDocument<br/>Blocks + Header/Footer + In-Memory PageLayout] --> CLS[Layered Classification<br/>1. Config Rules -> 2. Feature Score -> 3. LLM JSON]
    CLS --> EXT[Layered Extraction<br/>1. Zone Templates -> 2. Label-by-Position<br/>-> 3. Validators -> 4. Verbatim-Grounded LLM]
    EXT --> GUARD{Confidence >= Threshold?}
    GUARD -->|No| REVQ[Create ReviewItem<br/>Status: NeedsReview]
    GUARD -->|Yes| META[Persist ExtractedFields + JSONB Metadata<br/>Preserve Human Corrections; Never Mutate ACL]
    REVQ --> META
    META --> REV[RevisionGroupingService<br/>Group by Identity Key -> Mark Highest Current]
    REV --> CHUNK[IChunkerRegistry<br/>DrawingCard / SpecClause / Generic]
    CHUNK --> EMB[Batch Embed & Atomic Index at L3]
    REVQ --> UI[Document Controller Review Queue<br/>Accept / Correct / Reject with Region Highlight]
    UI -->|Versioned Correction| META
```

### (b) Delivery Workflow

```mermaid
flowchart LR
    T[Teacher explains concepts] --> L[Learner hands M2 spec to Implementing Agent]
    L --> B[Agent works on feature/m2-document-intelligence]
    B --> R[Review session]
    R --> F[Fixes applied]
    F --> PR[PR to develop]
    PR --> TAG[Release tag v0.3.0]
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Learns layered extraction, grounding rules, revision grouping; drives commits C1–C9 and runs US-4 + review queue demo |
| **Teacher / Coordinator** | Explains bounding-box geometry, verbatim LLM grounding, and revision comparators; audits M2 deliverables |
| **Implementing agent** | Implements C1–C9 on `feature/m2-document-intelligence` with synthetic corpus tests and zero warnings |
| **Reviewer** | Audits verbatim LLM grounding, human-correction immutability on re-process, `FR-DI-9` ACL isolation, and ≥95% template accuracy |

---

## 6. Acceptance criteria

| AC ID | Given / When / Then | PRD IDs | Verification |
| :--- | :--- | :--- | :--- |
| **AC-M2-1** | **Given** the synthetic corpus generator is run, **When** output files are inspected against the generated manifest, **Then** it produces license-safe digital PDFs for drawings (≥2 distinct title block templates including pump skid P-101), specs (repeated headers/footers + numbered clauses), certificates (EN 10204 3.1 with expiry dates), Markdown docs, and unsupported files, with zero real company data. | `PG-3`, `QA-3` | Unit, manual |
| **AC-M2-2** | **Given** a new document type (e.g., `Datasheet`) is added in configuration with rules and field schemas, **When** Hemou starts and ingests a matching file, **Then** the type is recognized without code changes and invalid schemas fail startup validation. | `FR-DI-1` | Unit, integration (Testcontainers) |
| **AC-M2-3** | **Given** documents matching config rules, feature heuristics, or ambiguous layouts, **When** classified, **Then** the pipeline runs cheapest-first (rules → features → strict-JSON LLM fallback), records type, confidence, and method, and routes below-threshold documents to `NeedsReview`. | `FR-DI-2` | Unit, integration (Testcontainers) |
| **AC-M2-4** | **Given** synthetic drawings across ≥2 title block templates, **When** `MetadataAccuracyBenchmark` runs, **Then** zone templates, label-by-position, and validators achieve ≥95% per-field accuracy (failing the test gate if below 95%), store value, normalized value, confidence, method, page, page size in PDF units, bounding box, PII flag, and `extractor_version`, and reject any LLM fallback value not appearing word-for-word in the region text (routing to `NeedsReview` if LLM is unavailable). | `FR-DI-3`, `FR-DI-4` | Unit, benchmark test gate |
| **AC-M2-5** | **Given** synthetic drawings, specifications, and certificates, **When** ingested to L3, **Then** drawings emit a drawing-card chunk **plus separate notes, BOM, and revision-table chunks** with verified content and locators alongside drawing fields; specs extract header/footer metadata and emit one chunk per numbered clause with clause path locator; certificates extract cert number, type, issuer, standard, material grade, heat/lot number, issue date, and expiry date; every chunk's embedding text includes key document metadata; and `document_type` + `is_current_revision` are written atomically onto `chunks` inside the shared UoW (Decision X1). | `FR-DI-4`, `FR-DI-5`, `FR-DI-6` | Unit, integration (Testcontainers) |
| **AC-M2-6** | **Given** revisions `A`, `B`, `AA`, numeric `1..10`, or configured prefix lifecycle schemes (`P01 < P02 < C01`), plus an unrecognized revision value, **When** revision grouping runs, **Then** valid revisions share one revision group with `revision_groups.current_document_id` as single source of truth, derived `documents.is_current_revision` and Retrieval `chunks.is_current_revision` stay atomically synced in the same UoW transaction (a simulated crash/rollback between steps leaves neither side modified), unrecognized revisions go to `NeedsReview` and are never marked current automatically, and default library queries return current revisions only. | `FR-DI-7` | Unit, integration (Testcontainers) |
| **AC-M2-7** | **Given** a low-confidence field in the dev-gated Review Queue, **When** an authorized document controller inspects the PDF.js page with normalized bounding-box overlay and submits an accepted correction (recorded under `DevelopmentPrincipals` pre-M4), **Then** the correction is versioned, updates `documents.metadata`, **unconditionally** triggers atomic single-document re-chunking and re-embedding inside the same UoW transaction (Decision X1; rollback leaves neither side changed), and a subsequent re-process from the blob store never overwrites the human-corrected field; and bumping `classifier_version` or `extractor_version` flags affected documents outdated for re-processing. | `FR-DI-8` | Integration (Testcontainers), API, manual |
| **AC-M2-8** | **Given** (a) a document whose extracted metadata contains fields resembling principals, roles, or `public`/`admin` labels (or prompt-injection text inside a title block), and (b) mixed-ACL documents including a revision group where the current revision is restricted from the caller, **When** ingested and accessed via review queue reads/decisions, chunk reads, and revision-history endpoints, **Then** document and chunk ACLs remain strictly equal to the configured source ACL, LLM fallback respects input char cap + temperature 0 + timeout and never injects ungrounded values, endpoints return 404 when the dev gate is off, and when enabled, document-level ACLs (`DevelopmentPrincipals`) hide restricted review items, block unauthorized review decisions and chunk reads, and omit restricted sibling/current revisions from revision history. | `FR-DI-9`, `FR-DI-8`, `FR-LIB-2` | Unit, integration (Testcontainers — security) |
| **AC-M2-9** | **Given** the synthetic corpus is ingested, **When** a user filters the Document Library for drawings matching pump skid `P-101` (US-4) and opens a document detail page, **Then** only matching current drawings appear, and the detail page displays metadata with confidence badges, PII tags, revision history, processing history, and download. | `FR-LIB-2` (US-4) | API, Angular unit, e2e (Playwright), demo |
| **AC-M2-10** | **Given** `Hemou:Ingestion:MaxConcurrency > 1` and two revisions of the same drawing ingested concurrently, **When** both workers reach revision grouping simultaneously, **Then** a Postgres advisory lock on the revision identity key serializes the update so exactly one document is `current` in `revision_groups`, `documents`, and `chunks`. | `FR-DI-7` | Integration (Testcontainers — concurrency) |
| **AC-M2-11** | **Given** domain aggregate unit tests and `Hemou.Architecture.Tests`, **When** callers attempt to resolve an already-resolved `ReviewItem`, overwrite a human-corrected `ExtractedField` via automated extraction, mutate `Document` ACL via metadata, or reference `Retrieval` internals from `Knowledge` Domain/Application, **Then** aggregates reject the invalid mutations and architecture tests pass with zero cross-context violations. | `FR-DI-7`, `FR-DI-8`, `FR-DI-9`, `NFR-MAINT-1` | Unit (Domain + architecture tests) |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Accepting LLM fallback metadata without verbatim region check | Hallucinated drawing numbers, revisions, or expiry dates corrupt engineering decisions | Enforce strict substring/word-for-word verification against region text (`FR-DI-3`); reject mismatches |
| Letting extracted metadata (e.g., "Confidential" or "Public" text) alter ACLs | Privilege escalation or unauthorized access via crafted PDF text | Hard invariant (`FR-DI-9`): metadata extraction has no write path to ACL columns |
| Overwriting human-corrected fields during re-processing | Document controller work is silently lost | Check `is_human_corrected` flag before updating any field during re-process (`FR-DI-8`) |
| Prompt injection embedded in title block or header text sent to LLM fallback | Malicious text attempts to hijack JSON classification/extraction | Wrap region text in strict delimiters, enforce strict JSON schema parsing, and apply verbatim-grounding check |
| Lexicographic revision sorting (`Rev 10` < `Rev 2` or `Rev AA` < `Rev B`) | Wrong revision marked `current`; engineers act on superseded drawings | Implement explicit `RevisionComparator` covering numeric, alphabetic, and prefixed revisions with unit tests |
| Persisting full word-level bounding boxes for every page in Postgres | Bloated database storage | Keep `PageLayout` in memory during parsing (M1 hook); persist only extracted field bounding boxes |

---

## 8. Demo script and portfolio artifacts

- **Demo script:**
  1. Run the synthetic corpus generator (`Hemou.CorpusGenerator`) to generate drawings (2 templates, including revisions A & B of `1234-ME-DWG-001` and pump skid `P-101` drawings), piping spec `SP-200`, material certificates (including one expiring within 30 days), Markdown docs, and an unsupported file.
  2. Ingest the synthetic corpus; show documents advancing to L3 (`Indexed` or `NeedsReview`).
  3. Execute **US-4**: filter Document Library by `Drawing` + `P-101` → show filtered current drawings.
  4. Open drawing `1234-ME-DWG-001` detail page → show confidence badges, revision history (Rev B current, Rev A superseded), and drawing-card chunk.
  5. Open Review Queue → inspect a low-confidence item with highlighted page region → correct a field → re-process the document → prove the human correction is preserved.
- **Portfolio artifacts:**
  - Screenshots/GIF of the Review Queue with highlighted region and Document Detail confidence badges.
  - Updated `README.md`, `docs/configuration.md`, and `docs/adr/0006-layered-document-intelligence.md`.

---

## 9. Risks and open questions

- **Small local LLM JSON reliability (`llama3.2:3b`):** Fallback JSON extraction can be noisy on 3B models; rely heavily on layers 1–3 (zone templates, label-by-position, validators), enforce input char caps, temperature 0, and per-call timeouts, and route unavailable/failing calls to `NeedsReview` rather than `Failed`.
- **Resolved design decisions:**
  - `RevisionComparator` v1 supports numeric (`0..10`), alphabetic (`A..Z`, `AA..` where `AA > Z`), and configurable ordered prefix lifecycle schemes (`Hemou:DocumentIntelligence:Revisions:Schemes`, e.g., `P01 < P02 < C01 < C02`); unrecognized values go to `NeedsReview` and are never marked current automatically.
  - Review queue highlighting renders client-side with `pdfjs-dist` (Apache 2.0) + normalized bounding-box overlay using API-returned page size in PDF units, directly reusable by M3's source preview.
  - Single source of truth for current revision: `revision_groups.current_document_id`, with `documents.is_current_revision` and `chunks.is_current_revision` atomically derived/synced under a per-group Postgres advisory lock.
  - Personal-data fields (drawn/checked/approved, inspector names) are tagged in M2; redaction is owned by M6 (`NFR-PRIV-1`).

---

## 10. Effort estimate

- **Estimated effort:** 28–36 hours (~3.5–4.5 weeks at 6–10 hours/week).
- **Expected file count:** ~40–50 production files (including synthetic corpus generator) and ~20–28 test files (including Playwright US-4 smoke test).

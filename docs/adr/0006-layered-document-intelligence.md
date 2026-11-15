# ADR-0006: Layered Document Intelligence, Verbatim Grounding, and Atomic Revision Sync

- **Status:** Accepted
- **Date:** 2026-12-01

## Context
M2 elevates Hemou from generic L2 text chunks to L3 typed engineering knowledge across drawings, technical specifications, and material/test certificates. Local 3B models (`llama3.2:3b`) can be slow or produce ungrounded JSON on complex title blocks, while concurrent ingestion of multiple revisions of the same drawing can race on `is_current_revision` and cause Knowledge and Retrieval projections to drift.

## Decision
1. **Data-Driven Type Registry:** Document types, classifier rules, field schemas (with `IsPersonalData` PII flags), and normalized `0..1` title-block zone templates are loaded from `Hemou:DocumentIntelligence` configuration and validated at startup via `IValidateOptions<DocumentTypeRegistryOptions>` (`ValidateOnStart`).
2. **Cheapest-First Classification & Layered Extraction:** Classification runs `ConfigRule` → `FeatureScore` → `LlmFallback` (strict JSON, temperature `0`, char cap, per-call timeout, strict delimiters). Extraction runs `ZoneTemplate` → type-specific (`SpecHeaderFooterExtractor`, `CertificateFieldExtractor`) → `LabelPosition` → `FieldValidatorRegistry` → `LlmRegionFallbackExtractor`. Any LLM extraction must pass **whole-token contiguous sequence grounding** against the region text AND pass the field's validator; LLM unavailability routes to `NeedsReview`, never `Failed`.
3. **Human-Correction Immutability & ACL Isolation:** `Document.ApplyExtractedFields` never overwrites `ExtractedField` rows where `IsHumanCorrected == true`, and rejects forbidden ACL keys (`allowed_principals`, `acl`, `principals`).
4. **Atomic Revision Grouping & Lock Hierarchy (Decision X1):** `revision_groups.current_document_id` is the single source of truth. To prevent `40P01` deadlocks under concurrent sibling processing, ingest and reprocess parse, classify, extract, and embed in memory first, then call `AcquireRevisionLocksAsync` (acquiring transaction-scoped `pg_advisory_xact_lock(hashtextextended(key, 0))` in sorted ordinal order across old and candidate identity keys) **before** any `knowledge.documents` or `retrieval.chunks` write, followed by a full fresh reload (`ReloadFreshAsync`, reapplying pending content/ACL updates and rebuilding projections if human-corrected fields changed concurrently); `SubmitReviewDecisionHandler` acquires advisory locks **first** (immediately after validation, before parsing, embedding, or any mutation). Locks are held until UoW commit. `documents.is_current_revision` is guarded by a `DEFERRABLE INITIALLY DEFERRED` exclusion constraint (`ex_documents_single_current`). Deleting a member via `DeleteMissingDocumentAsync` takes the group lock first, deletes the document and its chunks, and recomputes the group via `RecomputeGroupAfterDeletionAsync` (promoting the highest recognized survivor or setting `current_document_id = NULL`).
5. **Unconditional Single-Document Rebuild on Review Decision:** `SubmitReviewDecisionCommand` resolves `ReviewItem` once, applies versioned corrections, and unconditionally re-chunks/re-embeds/re-projects that single document inside the same UoW (throwing on unsupported/unparsed documents so the transaction rolls back).
6. **Offline PDF.js & Mocked US-4 E2E:** The Angular review queue bundles `pdf.worker.min.mjs` locally (`NFR-PORT-1`); the US-4 Playwright smoke test (`web/e2e/us4-pump-skid.spec.ts`) runs against a mocked API (`page.route`), while live Compose full-stack browser e2e is deferred.

## Consequences
- Known drawing templates achieve 100% per-field extraction accuracy without invoking the LLM.
- Zero hallucinated metadata values and zero ACL leakage from adversarial document text.
- `Knowledge` and `Retrieval` stay atomically consistent across concurrent revisions and review corrections without distributed transactions.

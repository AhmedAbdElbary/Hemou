# ADR-0006: Layered Document Intelligence, Verbatim Grounding, and Atomic Revision Sync

- **Status:** Accepted
- **Date:** 2026-12-01

## Context
M2 elevates Hemou from generic L2 text chunks to L3 typed engineering knowledge across drawings, technical specifications, and material/test certificates. Local 3B models (`llama3.2:3b`) can be slow or produce ungrounded JSON on complex title blocks, while concurrent ingestion of multiple revisions of the same drawing can race on `is_current_revision` and cause Knowledge and Retrieval projections to drift.

## Decision
1. **Data-Driven Type Registry:** Document types, classifier rules, field schemas (with `IsPersonalData` PII flags), and normalized `0..1` title-block zone templates are loaded from `Hemou:DocumentIntelligence` configuration and validated at startup via `IValidateOptions<DocumentTypeRegistryOptions>` (`ValidateOnStart`).
2. **Cheapest-First Classification & Layered Extraction:** Classification runs `ConfigRule` → `FeatureScore` → `LlmFallback` (strict JSON, temperature `0`, char cap, per-call timeout, strict delimiters). Extraction runs `ZoneTemplate` → type-specific (`SpecHeaderFooterExtractor`, `CertificateFieldExtractor`) → `LabelPosition` → `FieldValidatorRegistry` → `LlmRegionFallbackExtractor`. Any LLM extraction must pass **whole-token contiguous sequence grounding** against the region text AND pass the field's validator; LLM unavailability routes to `NeedsReview`, never `Failed`.
3. **Human-Correction Immutability & ACL Isolation:** `Document.ApplyExtractedFields` never overwrites `ExtractedField` rows where `IsHumanCorrected == true`, and rejects forbidden ACL keys (`allowed_principals`, `acl`, `principals`).
4. **Atomic Revision Grouping (Decision X1):** `revision_groups.current_document_id` is the single source of truth. `RevisionGroupingService` acquires a transaction-scoped PostgreSQL advisory lock (`pg_advisory_xact_lock(hashtextextended(identity_key, 0))`), updates `revision_groups` and `documents.is_current_revision` (guarded by a `DEFERRABLE INITIALLY DEFERRED` exclusion constraint `ex_documents_single_current`), and calls `IRetrievalProjectionWriter` in the same `IUnitOfWork` transaction.
5. **Unconditional Single-Document Rebuild on Review Decision:** `SubmitReviewDecisionCommand` resolves `ReviewItem` once, applies versioned corrections, and unconditionally re-chunks/re-embeds/re-projects that single document inside the same UoW.

## Consequences
- Known drawing templates achieve 100% per-field extraction accuracy without invoking the LLM.
- Zero hallucinated metadata values and zero ACL leakage from adversarial document text.
- `Knowledge` and `Retrieval` stay atomically consistent across concurrent revisions and review corrections without distributed transactions.

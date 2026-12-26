window.HEMOU_COURSE = window.HEMOU_COURSE || {};

window.HEMOU_COURSE.assumptions = {
  items: [
    // =========================================================================
    // Milestone M1 (A-01 .. A-51) — 51 items
    // =========================================================================
    {
      id: "A-01",
      milestone: "M1",
      area: "Process",
      statement:
        "Branch feature/m1-ingestion-core-open-file-model created locally from e60c33e; Hydrogen coder works on its own worktree branch; Opus lead reviews and fast-forwards verified commits.",
      rationale: "Isolates reviewable work; user forbade pushes/PRs.",
      alternatives: "Single shared branch",
      chosenImpact: "Nothing pushed to origin; PR/tag steps of QA-5 left to user.",
      alternativeImpact: "Would mix unreviewed coding work with verified commits and risk accidental pushes or merge conflicts.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-02",
      milestone: "M1",
      area: "Architecture",
      statement:
        "Hemou.Application may reference Microsoft.Extensions.AI.Abstractions (plus Mediator.Abstractions, Logging/DI abstractions).",
      rationale:
        "Provider-neutral MS abstraction; avoids re-wrapping streaming chat semantics and risking M0 regression in C0.",
      alternatives: "Own IChatModel port in Application",
      chosenImpact: "Domain/SharedKernel stay pure; vendor Ollama code stays in Infrastructure.",
      alternativeImpact:
        "Would force re-implementing streaming chat abstractions and risk M0 streaming regressions during the C0 refactor.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-03",
      milestone: "M1",
      area: "Persistence",
      statement:
        "Per-context Postgres schemas (knowledge.*, retrieval.*) implement the spec's per-context schema/table-prefix convention while keeping spec table names.",
      rationale: "Lets architecture tests inspect SQL/EF mappings per bounded context.",
      alternatives: "Table name prefixes",
      chosenImpact: "Queries must be schema-qualified.",
      alternativeImpact:
        "Table prefixes in a single public schema weaken bounded-context isolation checks and clutter table names.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-04",
      milestone: "M1",
      area: "Architecture",
      statement:
        "Mediator.SourceGenerator 3.0.2 (MIT) referenced only by Hemou.Api composition root (and test hosts); Application references Mediator.Abstractions.",
      rationale: "Source generator must run in the assembly that wires DI.",
      alternatives: "In-house mediator; MediatR v13+ (commercial, rejected)",
      chosenImpact: "Zero runtime reflection dispatch overhead and full MIT licensing compliance across all projects.",
      alternativeImpact:
        "MediatR v13+ violates the permissive-only licensing policy; an in-house mediator adds maintenance burden for pipeline behaviors and streaming.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-05",
      milestone: "M1",
      area: "Architecture",
      statement:
        "UnitOfWorkBehavior only wraps commands implementing ITransactionalCommand; IUnitOfWork resolved lazily.",
      rationale: "No DB existed in C0; streaming chat must not open a transaction.",
      alternatives: "Wrap all commands",
      chosenImpact: "Non-transactional commands do not get UoW semantics.",
      alternativeImpact:
        "Wrapping every command would hold open PostgreSQL connections/transactions across long-running streaming LLM calls.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-06",
      milestone: "M1",
      area: "Testing",
      statement:
        "Hemou.Api.Tests created in C0 (earlier than C1b) to hold AC-M1-14 regression tests; tests were run against original M0 code first.",
      rationale: "Zero-behavior-change proof requires baseline tests before refactor.",
      alternatives: "Snapshot payloads only",
      chosenImpact: "Establishes executable regression proof of zero M0 behavior change across the DDD refactor.",
      alternativeImpact:
        "Snapshot-only checks miss HTTP status, validation payload, and streaming SSE framing parity against M0.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-07",
      milestone: "M1",
      area: "Validation",
      statement:
        "Command validation uses IValidatableCommand self-validation + ValidationBehavior throwing CommandValidationException mapped to ValidationProblem.",
      rationale: "Keeps M0 400 payload identical; no extra validation dependency.",
      alternatives: "FluentValidation (Apache-2.0)",
      chosenImpact: "Validation rules live on command records.",
      alternativeImpact:
        "Adding FluentValidation introduces another external package and validator wiring without changing the 400 ProblemDetails shape.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-08",
      milestone: "M1",
      area: "Architecture",
      statement:
        "Domain events published through a single non-generic DomainEventNotification(IDomainEvent) because Mediator.SourceGenerator 3.0.2 rejects open-generic notifications (MSG0005).",
      rationale: "Source-generator limitation.",
      alternatives: "Generic DomainEventNotification<T>",
      chosenImpact: "Handlers switch on event type.",
      alternativeImpact:
        "Open-generic DomainEventNotification<T> fails source generation with compile error MSG0005 in Mediator.SourceGenerator 3.0.2.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-09",
      milestone: "M1",
      area: "Configuration",
      statement:
        "DatabaseOptions validates ConnectionStrings:Hemou with [Required]; UserSecretsId=hemou-api-dev; connection string removed from appsettings.json.",
      rationale: "L6 fail-fast; secrets never committed.",
      alternatives: "Custom startup check",
      chosenImpact: "Developers must set user-secret or ConnectionStrings__Hemou.",
      alternativeImpact:
        "A custom imperative check duplicates Options validation, and leaving connection strings in appsettings.json risks credential commits.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-10",
      milestone: "M1",
      area: "Ops",
      statement:
        "Ollama memory defaults in .env.example: MAX_LOADED_MODELS=2, NUM_PARALLEL=1, KEEP_ALIVE=5m, FLASH_ATTENTION=1, KV_CACHE_TYPE=q8_0; all HEMOU_*/OLLAMA_* compose vars use :? fail-fast (incl. image tag).",
      rationale: "Fits ~4.8 GB CPU-only budget with chat + embedding model.",
      alternatives: "Keep defaults in compose",
      chosenImpact: "Compose refuses to start without a complete .env.",
      alternativeImpact:
        "Silent compose defaults risk running unpinned images or exhausting the 4.8 GB container RAM limit under concurrent Ollama loads.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-11",
      milestone: "M1",
      area: "Security",
      statement:
        "L2 client error messages are generic (\"AI provider is unreachable.\", \"AI provider returned {status}.\", \"AI provider failed to respond.\"); endpoint URL no longer logged/returned.",
      rationale: "PRD rule 7 (no internal details to clients).",
      alternatives: "Keep host but redact path",
      chosenImpact: "Intentional M0 contract change limited to ProblemDetails.detail text.",
      alternativeImpact:
        "Exposing internal hosts in error responses leaks internal topology and service names to untrusted clients.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-12",
      milestone: "M1",
      area: "Persistence",
      statement:
        "retrieval.chunks has no FK to knowledge.documents; consistency guaranteed by shared UoW transaction (Decision X1).",
      rationale: "Cross-context FK would couple Retrieval to Knowledge tables.",
      alternatives: "Cross-schema FK with ON DELETE CASCADE",
      chosenImpact: "Projection writer must delete chunks explicitly.",
      alternativeImpact:
        "A cross-schema FK violates bounded-context database isolation and blocks extracting Retrieval into its own store later.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-13",
      milestone: "M1",
      area: "Persistence",
      statement:
        "tsvector generated from regconfig column fts_config (default english) so the generated expression is immutable.",
      rationale: "text->regconfig cast is not immutable in generated columns.",
      alternatives: "Trigger-maintained tsvector",
      chosenImpact: "Per-chunk FTS config possible.",
      alternativeImpact:
        "Trigger-maintained tsvector adds PL/pgSQL trigger overhead on every chunk write instead of PostgreSQL native generated columns.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-14",
      milestone: "M1",
      area: "SharedKernel",
      statement: "IHasDomainEvents interface implemented by AggregateRoot.",
      rationale: "EfCoreUnitOfWork collects events from ChangeTracker without reflection.",
      alternatives: "Reflection over generic AggregateRoot<TId>",
      chosenImpact: "Small public SharedKernel addition.",
      alternativeImpact:
        "Reflection over generic AggregateRoot<TId> is fragile, slower, and harder to verify statically.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-15",
      milestone: "M1",
      area: "Persistence",
      statement:
        "Packages: Npgsql EF 10.0.0, Pgvector.EFCore 0.3.0, Pgvector 0.3.2, Dapper 2.1.100, dbup-postgresql 7.0.1 (all permissive).",
      rationale: "Match .NET 10; permissive licenses.",
      alternatives: "EF migrations (rejected: DbUp is sole migrator)",
      chosenImpact: "Versions pinned.",
      alternativeImpact:
        "EF Core migrations cannot cleanly author partial expression HNSW indexes, advisory locks, or generated tsvector DDL without raw SQL drift.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-16",
      milestone: "M1",
      area: "Persistence",
      statement: "IDbSession (public, Infrastructure) shares the EF Npgsql connection + transaction with Dapper writers.",
      rationale: "X1 atomic Knowledge+Retrieval commit requires one transaction.",
      alternatives: "TransactionScope / separate connections",
      chosenImpact: "All writers in a command share one transaction.",
      alternativeImpact:
        "TransactionScope escalates or complicates Npgsql pooling, and separate connections break atomic X1 Knowledge+Retrieval commits.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-17",
      milestone: "M1",
      area: "Persistence",
      statement:
        "DbUp journal in hemou_meta.schemaversions; startup migrations only when Hemou:Persistence:RunMigrationsOnStartup=true (Dev true, default false).",
      rationale: "Keep context schemas clean; explicit opt-in outside Dev.",
      alternatives: "public journal; separate migrator CLI",
      chosenImpact: "Non-dev deploys must enable flag or run migrations explicitly.",
      alternativeImpact:
        "Auto-migrating unconditionally in production risks unsafe concurrent schema changes; putting the journal in public pollutes context schemas.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-18",
      milestone: "M1",
      area: "Storage",
      statement:
        "AWSSDK.S3 4.1.3 (Apache-2.0) for S3-compatible store; SeaweedFS (Apache-2.0) as reference target; unit-tested with DispatchProxy fake, no container in tests.",
      rationale: "License policy forbids AGPL MinIO; keep test run light.",
      alternatives: "MinIO (AGPL, rejected); SeaweedFS container in tests",
      chosenImpact: "S3 path only unit-tested in M1.",
      alternativeImpact:
        "MinIO violates the permissive OSS policy (AGPL-3.0); running SeaweedFS containers in every M1 test run inflates local RAM/CI time.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-19",
      milestone: "M1",
      area: "Storage",
      statement:
        "Local blob layout {root}/{hash[0..2]}/{hash}; temp-file + atomic move; hash validated before any path use.",
      rationale: "Content addressing + path-traversal safety.",
      alternatives: "Flat directory",
      chosenImpact: "Dedup by file existence.",
      alternativeImpact:
        "A flat directory degrades filesystem directory-entry lookups at high blob counts and lacks two-hex-char fanout.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-20",
      milestone: "M1",
      area: "Formats",
      statement:
        "Sniff head size Hemou:Formats:SniffHeadBytes=512; text/plain matched by declared extension (.md->Markdig, .txt->PlainText); unknown text ext (.log) -> Unsupported(Unknown).",
      rationale: "Plain text cannot be distinguished from Markdown by magic bytes.",
      alternatives: "Treat all text as plain text",
      chosenImpact: "Adding text formats requires config rules.",
      alternativeImpact:
        "Treating all text files identically would lose Markdown heading/section parsing or falsely index arbitrary .log/.ini files.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-21",
      milestone: "M1",
      area: "Storage",
      statement:
        "Blob GC selects reference_count=0 rows FOR UPDATE SKIP LOCKED, deletes rows, commits, then deletes bytes (post-commit).",
      rationale: "Bytes are not transactional; prefer re-collectable orphan files over orphan rows.",
      alternatives: "Delete bytes inside transaction",
      chosenImpact: "Rare orphan files possible after crash.",
      alternativeImpact:
        "Deleting blob bytes before commit would leave dangling DB rows pointing to missing files if the transaction rolled back.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-22",
      milestone: "M1",
      area: "Parsing",
      statement: "PdfPig 0.1.16 (Apache-2.0), Markdig 1.6.0 (BSD-2).",
      rationale: "Permissive, pure-managed parsers.",
      alternatives: "iText (AGPL, rejected); Docnet/PDFium (native)",
      chosenImpact: "No OCR in M1; image PDFs -> NeedsOcr.",
      alternativeImpact:
        "iText carries an AGPL license; native PDFium/Docnet bindings complicate cross-platform container builds and memory isolation.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-23",
      milestone: "M1",
      area: "Parsing",
      statement:
        "Header/footer detection: top/bottom band lines, digits normalized to #, repeated on >= HeaderFooterRepeatThreshold of pages, only when pageCount >= HeaderFooterMinPages (3).",
      rationale: "Spec rule; page numbers vary per page.",
      alternatives: "ML layout analysis",
      chosenImpact: "Heuristic may miss varied headers.",
      alternativeImpact:
        "ML layout analysis adds heavy model RAM/CPU dependencies inappropriate for M1's deterministic pure-managed parser.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-24",
      milestone: "M1",
      area: "Parsing",
      statement:
        "Parse timeout is cooperative (linked CTS checked between pages); GuardedDocumentParser buffers up to MaxBytes in memory and fails over-size input.",
      rationale: "PdfPig is synchronous; no process isolation in M1.",
      alternatives: "Out-of-process parser sandbox (later milestone)",
      chosenImpact: "A pathological single page could exceed the timeout.",
      alternativeImpact:
        "Deferring any in-process byte/time guard until M7 ParseWorker would leave M1 unprotected against oversized PDFs.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-25",
      milestone: "M1",
      area: "Parsing",
      statement:
        "Encrypted-PDF path handled (PdfDocumentEncryptedException -> Failed with safe message) but not covered by an automated test: PdfPig builder cannot emit encrypted PDFs.",
      rationale: "Avoid committing binary fixtures of unknown provenance.",
      alternatives: "Commit an encrypted fixture",
      chosenImpact: "Manual verification only for encrypted PDFs.",
      alternativeImpact:
        "Committing an opaque binary PDF fixture violates provenance hygiene and complicates reproducible builds.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-26",
      milestone: "M1",
      area: "Architecture",
      statement:
        "Foreign-schema scanner in arch tests matches only SQL keyword context (FROM/JOIN/INTO/UPDATE/TABLE schema.table).",
      rationale: "Avoid false positives on C# member access like code.Content.",
      alternatives: "Full SQL parser",
      chosenImpact: "Raw SQL with unusual syntax could evade the check.",
      alternativeImpact:
        "Integrating a full SQL parser in architecture tests adds dependency weight when keyword-context regex already catches standard Dapper queries.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-27",
      milestone: "M1",
      area: "Chunking",
      statement: "Token estimate = ceil(chars/3.5) * (1 + 0.05 margin) via Hemou:Knowledge:TokenCounter.",
      rationale: "Spec: chars/3.5 + safety margin; no tokenizer dependency.",
      alternatives: "Real tokenizer (tiktoken/HF)",
      chosenImpact: "Budgets are approximate.",
      alternativeImpact:
        "Coupling Domain/Application chunking to a model-specific tokenizer breaks provider neutrality and requires model vocab files.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-28",
      milestone: "M1",
      area: "Chunking",
      statement:
        "GenericDocumentClassifier is pure Domain code returning \"Generic\"; ChunkingBudget VO duplicated in Knowledge and Retrieval Domain.",
      rationale: "Seam for M2 classifier; avoids cross-context Domain dependency.",
      alternatives: "Shared VO in SharedKernel",
      chosenImpact: "Small duplication.",
      alternativeImpact:
        "Placing context-specific ChunkingBudget in SharedKernel would bloat SharedKernel with Knowledge/Retrieval domain concepts.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-29",
      milestone: "M1",
      area: "Retrieval",
      statement:
        "Knowledge reads index profiles via IIndexProfileProvider / IndexProfileDescriptor contract DTO; EmbeddingBatchOptions lives in Retrieval Infrastructure.",
      rationale: "Knowledge may depend only on Retrieval.Contracts.",
      alternatives: "Knowledge reads config directly",
      chosenImpact: "Clean context boundary.",
      alternativeImpact:
        "Reading Retrieval configuration directly from Knowledge breaks bounded-context encapsulation and fails NetArchTest isolation rules.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-30",
      milestone: "M1",
      area: "Retrieval",
      statement:
        "Projection replace = DELETE by document_id + INSERT all rows inside the ambient UoW transaction; all-zero or wrong-length vectors rejected.",
      rationale: "X1 atomic swap; L1 parity.",
      alternatives: "Upsert/diff by ordinal",
      chosenImpact: "Simple; rewrites all chunks on change.",
      alternativeImpact:
        "Ordinal diffing/upserts risk leaving trailing stale chunks when a document shrinks and complicate atomic projection sync.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-31",
      milestone: "M1",
      area: "Ingestion/Blob",
      statement:
        "IngestionWorker begins the per-document UoW before IngestDocumentService calls PutAsync; if the transaction rolls back, blob bytes may remain on disk without a knowledge.blobs row.",
      rationale:
        "Content-addressed idempotent writes; filesystem/S3 I/O cannot participate in Postgres transaction rollback; re-ingest dedups to the same hash.",
      alternatives: "Two-phase staging dir; outbox for blob writes",
      chosenImpact: "Possible orphan bytes on rollback; a future disk-vs-DB sweep can reclaim. Low risk in M1.",
      alternativeImpact:
        "Two-phase staging directories or blob outboxes add cross-storage state machines for rare rollback cases already safe under SHA-256 deduplication.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-32",
      milestone: "M1",
      area: "Ingestion/Worker",
      statement:
        "Each document is processed in its own UoW; job counters/heartbeat are updated in separate short transactions; MaxConcurrency=1 in M1.",
      rationale: "Short transactions; simple crash resume and per-document failure isolation.",
      alternatives: "Single transaction per job; parallel document processing",
      chosenImpact: "A crashed job re-runs; unchanged docs are skipped with 0 embedding calls.",
      alternativeImpact:
        "A single transaction per job holds long locks and rolls back an entire source corpus if one document fails.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-33",
      milestone: "M1",
      area: "Ingestion/Jobs",
      statement:
        "Jobs use a lease_token UUID (0002_job_lease_token.sql), a background renewal loop (LeaseRenewalIntervalSeconds < StaleJobTimeoutSeconds), and fenced SQL predicates (WHERE id=@id AND lease_token=@token AND status='Running') across progress, completion, failure, and per-document commit (VerifyLeaseInTransactionAsync). Stale Running jobs are reclaimed via FOR UPDATE SKIP LOCKED with a new lease_token, and Requeue resets counters (per-attempt semantics: counters reflect the active/final attempt, where already-indexed unchanged files count as Skipped).",
      rationale:
        "Prevents split-brain overwrites and duplicate counter inflation after crash recovery without an external scheduler.",
      alternatives: "Lease table; advisory locks; cumulative cross-attempt counters",
      chosenImpact: "A worker that loses its lease cancels immediately and cannot mutate the job or commit documents.",
      alternativeImpact:
        "Without lease_token fencing, a paused worker waking after stale reclamation would overwrite the new owner's progress/completion and inflate counters.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-34",
      milestone: "M1",
      area: "SharedKernel/Principal",
      statement:
        "Principal.Parse accepts \"kind:id\" (user/group/role); unknown or missing kind falls back to Role with the full string as identifier.",
      rationale: "Configured principals in appsettings are simple strings.",
      alternatives: "Throw on unknown kind",
      chosenImpact: "A typo like \"grp:x\" becomes role \"grp:x\" (still deny-by-default; must match exactly).",
      alternativeImpact:
        "Throwing on unknown prefixes could crash startup on custom role names; deny-by-default exact matching prevents unauthorized grants.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-35",
      milestone: "M1",
      area: "Ingestion/Samples",
      statement:
        "samples/knowledge has 3 synthetic Markdown docs, a 2-page PdfPig-generated PDF and a fake tool.exe (text starting with MZ); dev source docs-dev uses group:engineering.",
      rationale: "License-safe deterministic fixtures for smoke tests and AC demo.",
      alternatives: "Real public documents",
      chosenImpact: "No real IP; PDF is small and digital-only.",
      alternativeImpact:
        "Using real third-party documents introduces copyright/IP ambiguity and non-deterministic test fixtures.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-36",
      milestone: "M1",
      area: "Infrastructure packages",
      statement:
        "Microsoft.Extensions.Hosting.Abstractions 10.0.0 added to Infrastructure for BackgroundService; Mediator.SourceGenerator added to test projects to dispatch commands/queries in integration tests (Application.Tests references Infrastructure for that reason).",
      rationale: "Worker hosting; tests need the generated mediator.",
      alternatives: "Host worker in Api project",
      chosenImpact: "Clean Infrastructure worker hosting with MIT-licensed test-only mediator generation.",
      alternativeImpact:
        "Moving IngestionWorker into Hemou.Api would scatter Infrastructure background execution concerns into the HTTP composition root.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-37",
      milestone: "M1",
      area: "Security/Gate",
      statement:
        "EnableAdminEndpoints=true outside Development fails startup (InvalidOperationException); appsettings.Development.json enables it with DevelopmentPrincipals=[group:engineering].",
      rationale: "Spec: Development only; fail-fast prevents accidental exposure.",
      alternatives: "Silently skip mapping with a warning",
      chosenImpact: "Misconfigured non-dev deploys fail loudly.",
      alternativeImpact:
        "Silently skipping or warning risks leaving unauthenticated admin endpoints active if environment config drifts.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-38",
      milestone: "M1",
      area: "Security/ACL",
      statement:
        "Pre-M4 caller identity = configured DevelopmentPrincipals (no auth). Unauthorized/missing/deleted docs all return 404 to avoid existence leaks; empty principal list sees nothing.",
      rationale: "Deny-by-default until real identity arrives in M4.",
      alternatives: "403 for forbidden",
      chosenImpact: "Replace principal source in M4.",
      alternativeImpact:
        "Returning 403 for unauthorized document IDs leaks document existence to callers outside the ACL.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-39",
      milestone: "M1",
      area: "API/Download",
      statement:
        "Download streams bytes through the API with stored detected MIME, attachment Content-Disposition (sanitized, RFC 5987) and X-Content-Type-Options: nosniff; blob hashes/paths never exposed.",
      rationale: "NFR-SEC-3: never expose the blob store.",
      alternatives: "Pre-signed S3 URLs",
      chosenImpact: "Bandwidth passes through the API; fine at M1 scale.",
      alternativeImpact:
        "Pre-signed S3 URLs expose internal blob keys/buckets and bypass per-request API ACL validation.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-40",
      milestone: "M1",
      area: "API/Health",
      statement:
        "GET /api/health always mapped; Healthy/Degraded -> 200, Unhealthy (DB down) -> 503; components DB, pgvector, AI, blob store, worker, queue depth; no exception text or secrets.",
      rationale: "AC-M1-10 health reporting with safe output.",
      alternatives: "ASP.NET HealthChecks UI format",
      chosenImpact: "Orchestrators should treat only 503 as down.",
      alternativeImpact:
        "HealthChecks UI format adds extra packages and risks exposing raw exception strings unless heavily customized.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-41",
      milestone: "M1",
      area: "Library/Query",
      statement:
        "Library list: page size bounded by LibraryQueryOptions.MaxPageSize; sort whitelist (updatedAt desc default); search is ILIKE on file name/title with escaped wildcards.",
      rationale: "Safe dynamic sorting without SQL injection.",
      alternatives: "Full-text search on title",
      chosenImpact: "Sufficient for M1 browsing.",
      alternativeImpact:
        "Full-text search alone misses partial filename substring queries like drawing numbers during library browsing.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-42",
      milestone: "M1",
      area: "Ingestion/Reprocess",
      statement:
        "IsOutdated is the single source of truth for reprocess jobs: OnlyOutdated=false marks all source docs outdated; worker processes outdated + Unsupported/NeedsOcr/Failed docs only. Failed re-ingestion deletes stale chunks.",
      rationale: "Prevents stale chunks and unneeded re-embedding.",
      alternatives: "Store a job-level filter",
      chosenImpact: "Failed docs drop out of retrieval until fixed.",
      alternativeImpact:
        "Storing transient job-level filters loses durable per-document state across restarts and risks leaving stale chunks searchable after failed re-ingestion.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-43",
      milestone: "M1",
      area: "Web",
      statement:
        "Library/Jobs are lazy-loaded standalone routes (/library, /jobs); jobs polling interval from environment.jobsPollIntervalMs (3000 ms), only while a job is Queued/Running; 404 from gated APIs shown as \"endpoints disabled or not accessible\".",
      rationale: "No hardcoded settings; graceful UX when admin endpoints are off.",
      alternatives: "SSE job progress",
      chosenImpact: "Small polling load; replace with push later.",
      alternativeImpact:
        "Building an SSE job-progress stream in M1 adds unnecessary backend complexity when 3s conditional polling suffices.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-44",
      milestone: "M1",
      area: "Release",
      statement:
        "v0.1.0 tag at 00c4601 created locally only (no push per instructions); publishing the remote tag + GitHub Release is a documented follow-up in CHANGELOG.",
      rationale: "Operating constraint: never push to origin.",
      alternatives: "Push tag",
      chosenImpact: "User must push the tag/release manually.",
      alternativeImpact: "Pushing the tag automatically would violate the strict local-only git rule.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-45",
      milestone: "M1",
      area: "CI",
      statement:
        ".github/workflows/ci.yml is reviewed and its steps run locally, but cannot be proven green on GitHub without a push.",
      rationale: "No push allowed.",
      alternatives: "Run with act",
      chosenImpact: "First PR run is the real verification.",
      alternativeImpact:
        "Running GitHub Actions locally via act requires extra Docker-in-Docker runner images outside the repo workflow.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-46",
      milestone: "M1",
      area: "Web/CI",
      statement:
        "Added \"lint\": \"tsc --noEmit\" to web/package.json using existing TypeScript compiler instead of adding ESLint dependencies.",
      rationale: "Keeps web/ zero new npm deps while giving CI a real type-check lint gate.",
      alternatives: "Install @angular-eslint/*",
      chosenImpact: "Style-only lint rules deferred; strict TS compilation enforced in CI.",
      alternativeImpact:
        "Installing @angular-eslint/* pulls a large transitive npm dependency tree that must be license- and vulnerability-audited.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-47",
      milestone: "M1",
      area: "Ops/Docker",
      statement:
        "web/Dockerfile uses nginxinc/nginx-unprivileged:1.31-alpine on port 8080; api healthcheck uses bash -c 'echo > /dev/tcp/127.0.0.1/8080' (no curl in aspnet:10.0).",
      rationale: "Non-root containers without installing extra packages into runtime images.",
      alternatives: "Install curl in Dockerfile",
      chosenImpact: "Both containers run unprivileged with working Compose healthchecks.",
      alternativeImpact:
        "Installing curl expands the runtime image attack surface and requires root apt/apk layers.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-48",
      milestone: "M1",
      area: "Security/CI",
      statement:
        ".github/workflows/ci.yml downloads MIT-licensed gitleaks CLI v8.30.1 (linux_x64.tar.gz) and verifies SHA-256 (551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb) instead of gitleaks/gitleaks-action@v2.",
      rationale:
        "gitleaks-action@v2 carries a commercial EULA; MIT CLI has no commercial restriction. Verified locally with gitleaks v8.30.1 across 85 commits (0 leaks).",
      alternatives: "Commercial action; TruffleHog",
      chosenImpact: "Requires periodic version/checksum bump via Dependabot or manual update.",
      alternativeImpact:
        "Using gitleaks-action@v2 introduces a commercial EULA conflict in the CI workflow.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-49",
      milestone: "M1",
      area: "Licensing",
      statement:
        "xunit.abstractions (Apache-2.0) and Npgsql (PostgreSQL License, permissive OSI-approved) are accepted dependencies.",
      rationale: "Confirmed permissive licenses compatible with Apache-2.0.",
      alternatives: "Replace Npgsql/xunit.abstractions or adopt a commercial Postgres driver",
      chosenImpact: "Compliant with repository licensing policy.",
      alternativeImpact:
        "Rejecting OSI-approved PostgreSQL/Apache-2.0 packages would block PostgreSQL connectivity and standard xUnit testing with no licensing benefit.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-50",
      milestone: "M1",
      area: "Chunking",
      statement:
        "StructureAwareChunker splits oversized whitespace-free words via binary-search slicing bounded by ITokenCounter so no chunk ever exceeds MaxTokens.",
      rationale: "Prevents single long tokens (e.g., base64/URLs/unbroken strings) from violating embedding context limits.",
      alternatives: "Truncate oversized words",
      chosenImpact: "Content is preserved losslessly across consecutive chunks.",
      alternativeImpact:
        "Truncating oversized tokens silently drops document content; leaving them unsplit overflows the embedding model context budget.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "A-51",
      milestone: "M1",
      area: "Events",
      statement:
        "DocumentIndexingCompleted is published post-commit from IngestionWorker only after a successful commit with ChunkCount > 0 (never on rollback or unchanged Skipped files).",
      rationale: "Downstream consumers only observe committed, non-empty index updates.",
      alternatives: "Publish inside IngestDocumentService before commit",
      chosenImpact: "Guarantees no phantom events on UoW rollback.",
      alternativeImpact:
        "Publishing inside IngestDocumentService before commit exposes downstream subscribers to phantom indexing events when the UoW rolls back.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },

    // =========================================================================
    // Milestone M2 (M2-A1 .. M2-A10, M2-L1 .. M2-L4, M2-C1 .. M2-C6) — 20 items
    // =========================================================================
    {
      id: "M2-A1",
      milestone: "M2",
      area: "Testing / Corpus",
      statement:
        "PdfPig embeds non-deterministic /ID and date metadata in PDF trailers even with IncludeDocumentInformation = false.",
      rationale:
        "Determinism tests normalize /ID, /CreationDate, and /ModDate while comparing all content and non-PDF files byte-for-byte.",
      alternatives: "Compare raw PDF bytes without normalizing trailers or switch to an external PDF library",
      chosenImpact: "Deterministic corpus verification in CI without flaky trailer diffs.",
      alternativeImpact:
        "Raw byte comparison fails every run on PDF trailer timestamps/IDs, while switching away from Apache-2.0 PdfPig risks license or native-binary overhead.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-A2",
      milestone: "M2",
      area: "Persistence / Migrations",
      statement:
        "Migration 0003 uses ADD COLUMN IF NOT EXISTS for documents.extractor_version, documents.is_outdated, chunks.document_type, chunks.is_current_revision.",
      rationale: "M1 0001 pre-created those columns as M2 hooks.",
      alternatives: "Unconditional ADD COLUMN in 0003 or alter 0001 directly",
      chosenImpact: "Idempotent migration across clean and M1-upgraded DBs.",
      alternativeImpact:
        "Unconditional ADD COLUMN fails with duplicate-column errors on M1 databases, and editing 0001 breaks DbUp journal checksums on upgraded DBs.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-A3",
      milestone: "M2",
      area: "Testing / Corpus",
      statement: "CorpusGeneratorOptions.ReferenceDate defaults to fixed 2026-06-01 (never DateTime.Now).",
      rationale: "Ensures certificate expiry fixtures (valid vs expiring within 30 days) remain deterministic.",
      alternatives: "Compute certificate issue/expiry dates dynamically relative to DateTime.UtcNow",
      chosenImpact: "Reproducible corpus manifests and tests.",
      alternativeImpact:
        "Dynamic wall-clock dates make generated PDFs, SHA-256 hashes, and US-2 expiry test assertions drift over time.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-A4",
      milestone: "M2",
      area: "Classification",
      statement:
        "Generic type has FilenameRegex rule \\.(md|markdown|txt)$ evaluated after domain types in RuleBasedClassifier.",
      rationale: "Plain Markdown/text files should index as Generic without routing to NeedsReview.",
      alternatives: "Route unclassified .md/.txt files through FeatureScoringClassifier or LlmFallbackClassifier to NeedsReview",
      chosenImpact: "Ambiguous PDFs still route to NeedsReview, while .md/.txt index cleanly.",
      alternativeImpact:
        "Routing plain Markdown and text files to NeedsReview would flood the human review queue and break M1 indexing parity.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-A5",
      milestone: "M2",
      area: "Chunking",
      statement: "DrawingChunker emits title-block, notes, bom, and revision-table chunks with normalized 0..1 bboxes.",
      rationale: "Supports US-1 \"what changed\" and PDF region highlighting.",
      alternatives: "Emit a single monolithic chunk per drawing page",
      chosenImpact: "Exact chunk locators in retrieval.chunks.",
      alternativeImpact:
        "A single drawing chunk mixes BOM, notes, and revision table together, degrading US-1 revision-change retrieval and bounding-box jump accuracy.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-A6",
      milestone: "M2",
      area: "Review",
      statement: "ReviewItem aggregate + EfReviewItemRepository persisted during C5 ingestion.",
      rationale: "Allows low-confidence/unrecognized-revision ingestion to record pending items immediately.",
      alternatives: "Derive review queue dynamically from ExtractedField confidence scores without a ReviewItem aggregate",
      chosenImpact: "Unified review persistence across ingestion and review queue.",
      alternativeImpact:
        "Dynamic confidence queries lack explicit single-resolution state transitions, reviewer attribution, and decision notes.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-A7",
      milestone: "M2",
      area: "Application / Knowledge",
      statement: "DocumentChunkIndexingService extracted in Hemou.Application.Knowledge.",
      rationale: "Shared by IngestDocumentService and SubmitReviewDecisionHandler to avoid duplicating chunk/embed/project logic.",
      alternatives: "Duplicate chunk-embed-project steps separately in ingestion and review handlers",
      chosenImpact: "Guarantees identical chunking and Decision X1 projection behavior.",
      alternativeImpact:
        "Duplicating indexing pipelines causes metadata-to-chunk divergence when human review corrections rebuild projections.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-A8",
      milestone: "M2",
      area: "Architecture",
      statement: "IRetrievalChunkReader in Application.Retrieval.Contracts implemented by PostgresRetrievalChunkReader.",
      rationale: "Preserves strict bounded-context SQL schema isolation (Knowledge never queries retrieval.chunks).",
      alternatives: "Query retrieval.chunks directly from Knowledge Dapper read handlers",
      chosenImpact: "Satisfies PersistenceSchemaConventionTests.",
      alternativeImpact:
        "Direct cross-schema SQL from Knowledge violates bounded-context isolation and fails automated architecture tests.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-A9",
      milestone: "M2",
      area: "Concurrency / Revisions",
      statement:
        "Lock hierarchy: ingest/reprocess parse/classify/extract/embed in memory, then call AcquireRevisionLocksAsync + ReloadFreshAsync (rebuilding projections if human-corrected fields changed); review decisions lock FIRST before parsing/embedding.",
      rationale:
        "Prevents 40P01 deadlocks and ensures concurrent human review corrections + replaced blobs/ACLs are never lost after lock acquisition.",
      alternatives: "Acquire revision locks before LLM/embedding I/O during ingestion, or omit ReloadFreshAsync",
      chosenImpact: "Zero deadlocks and zero stale-field regressions under concurrent reprocess/review.",
      alternativeImpact:
        "Holding advisory locks across slow LLM/embedding calls blocks concurrent reviews, while skipping ReloadFreshAsync silently overwrites concurrent human corrections or ACL edits.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-A10",
      milestone: "M2",
      area: "Revisions / Deletion",
      statement:
        "DeleteMissingDocumentAsync acquires the group lock, deletes doc + chunks, and calls RecomputeGroupAfterDeletionAsync.",
      rationale:
        "Deleting the current revision otherwise orphaned revision_groups.current_document_id and left survivors non-current.",
      alternatives: "Leave revision_groups untouched or rely on ON DELETE SET NULL without promoting a survivor",
      chosenImpact: "Automatic promotion of highest recognized survivor (or NULL when last member is deleted).",
      alternativeImpact:
        "Remaining sibling revisions would stay permanently marked non-current and vanish from default library and search queries.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-L1",
      milestone: "M2",
      area: "Process",
      statement: "Integration branch feature/m2-document-intelligence fast-forwarded from verified coder SHAs.",
      rationale: "Keeps clean linear milestone history and isolated phase gates.",
      alternatives: "Squash merge or work directly on develop",
      chosenImpact: "Auditable per-phase commits.",
      alternativeImpact:
        "Squashing hides per-commit phase gates and working directly on develop risks leaving broken intermediate commits on the main branch.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-L2",
      milestone: "M2",
      area: "Persistence / Revisions",
      statement: "M1 documents without a revision_group_id default to is_current_revision = true.",
      rationale: "Prevents existing M1 documents from disappearing from default current-only library queries.",
      alternatives: "Default is_current_revision to false until backfilled into revision groups",
      chosenImpact: "Backward-compatible library queries.",
      alternativeImpact:
        "Defaulting to false would hide all legacy M1 documents from library browsing and hybrid search until re-ingested.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-L3",
      milestone: "M2",
      area: "Persistence / Revisions",
      statement:
        "Single-current-revision DB guard is a DEFERRABLE INITIALLY DEFERRED exclusion constraint (ex_documents_single_current via btree_gist).",
      rationale:
        "EF Core orders same-table UPDATEs by PK, which would violate a non-deferrable partial unique index when flipping current.",
      alternatives: "Non-deferrable partial unique index WHERE is_current_revision = true",
      chosenImpact: "Safe revision flips inside a transaction while rejecting two current docs at commit.",
      alternativeImpact:
        "A non-deferrable unique index causes transient duplicate-key failures whenever EF Core emits the new-current UPDATE before the old-current UPDATE.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-L4",
      milestone: "M2",
      area: "Extraction / Grounding",
      statement: "LLM region fallback grounding requires contiguous whole-token sequence match AND field validator pass.",
      rationale:
        "Raw substring match allowed \"A\" to match \"ARRANGEMENT\" and \"1234\" to match \"1234-ME-DWG-001\".",
      alternatives: "Case-insensitive raw substring match against region text",
      chosenImpact: "Eliminates partial-token hallucinations.",
      alternativeImpact:
        "Substring matching accepts bogus single-letter revisions or truncated drawing numbers extracted from unrelated words.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-C1",
      milestone: "M2",
      area: "Extraction / Review",
      statement:
        "ExtractionMethod.HumanCorrection uses nullable bbox / page dimensions when a human adds a missing field.",
      rationale: "Avoids storing fabricated coordinates for fields that were never extracted from a PDF region.",
      alternatives: "Force zeroed [0,0,0,0] bounding boxes on manually added fields",
      chosenImpact: "Accurate UI overlay behavior.",
      alternativeImpact:
        "Zeroed coordinates would render misleading highlight boxes in the top-left corner of the PDF.js preview.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-C2",
      milestone: "M2",
      area: "Web / Offline",
      statement: "pdfjs-dist worker (pdf.worker.min.mjs) is bundled locally into /assets via angular.json.",
      rationale: "Offline-first requirement (NFR-PORT-1): zero CDN or external URLs in web/src.",
      alternatives: "Load pdf.worker.min.mjs from unpkg/jsdelivr CDN",
      chosenImpact: "Works in air-gapped deployments.",
      alternativeImpact:
        "CDN worker loading fails in offline/air-gapped enterprise environments and violates NFR-PORT-1.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-C3",
      milestone: "M2",
      area: "Security / Review",
      statement:
        "Pre-M4 reviewer identity is derived server-side from DevelopmentPrincipals[0] (ReviewEndpoints.ResolveReviewerPrincipal), ignoring any client-supplied reviewer.",
      rationale:
        "Prevents caller spoofing of ReviewItem.Reviewer / ExtractedField.CorrectedBy; swapped for OIDC principal in M4.",
      alternatives: "Accept reviewer principal from the HTTP request body",
      chosenImpact: "Tamper-resistant audit attribution pre-M4.",
      alternativeImpact:
        "Trusting client-supplied reviewer names allows arbitrary impersonation in human-correction history.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-C4",
      milestone: "M2",
      area: "Review / Projection",
      statement:
        "SubmitReviewDecisionHandler unconditionally rebuilds chunks/embeddings for Accept, Correct, and Reject, and throws on unsupported/unparsed documents.",
      rationale:
        "Keeps Knowledge metadata and Retrieval chunks strictly in sync in one UoW (Decision X1); throws roll back failed rebuilds.",
      alternatives: "Rebuild chunks only when metadata values changed, or swallow rebuild errors after resolving the review item",
      chosenImpact: "Zero metadata-to-chunk divergence.",
      alternativeImpact:
        "Conditional or best-effort rebuilds risk leaving stale chunk metadata/embeddings out of sync with resolved review state.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-C5",
      milestone: "M2",
      area: "Revisions / Review",
      statement:
        "Identity-field corrections lock both old and new revision identity keys in sorted ordinal order and recompute the old group's current_document_id.",
      rationale:
        "Prevents deadlocks and ensures the old group hands current status to its best remaining sibling (or null).",
      alternatives: "Lock only the target revision key or leave the old group's current_document_id unchanged",
      chosenImpact: "Consistent revision_groups, documents, and chunks across group moves.",
      alternativeImpact:
        "Unsorted multi-key locks cause Postgres 40P01 deadlocks, and neglecting the old group leaves a dangling or wrong current_document_id.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M2-C6",
      milestone: "M2",
      area: "Review / Status",
      statement: "SubmitReviewDecisionHandler keeps Document.Status == NeedsReview until HasOtherPendingAsync is false.",
      rationale:
        "Prevents a document with multiple pending review items from flipping to Indexed after resolving only one item.",
      alternatives: "Flip Document.Status to Indexed after resolving any single ReviewItem",
      chosenImpact: "Accurate NeedsReview queue status.",
      alternativeImpact:
        "Prematurely marking a document Indexed hides remaining unresolved low-confidence fields from document controllers.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },

    // =========================================================================
    // Milestone M3 (A-M3-01 .. A-M3-10) — 10 items
    // =========================================================================
    {
      id: "A-M3-01",
      milestone: "M3",
      area: "Persistence / Retrieval",
      statement:
        "Migration 0006 performs a one-time INSERT ... SELECT backfill from knowledge.documents into retrieval.document_metadata.",
      rationale:
        "Pre-M3 documents already exist in knowledge.documents; migrations are infrastructure-level while runtime Retrieval still has zero knowledge.* joins.",
      alternatives: "Require full corpus re-ingestion after upgrade or join knowledge.documents at query time",
      chosenImpact: "Safe to re-run (ON CONFLICT DO NOTHING); reversible by truncating retrieval.document_metadata.",
      alternativeImpact:
        "Runtime joins violate bounded-context isolation, and forcing a full re-ingestion burns unnecessary embedding compute for already-indexed M2 documents.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-M3-02",
      milestone: "M3",
      area: "Persistence / pgvector",
      statement: "ix_retrieval_chunks_docs_hnsw includes vector_dims(embedding) = 1024 in its partial predicate.",
      rationale:
        "retrieval.chunks.embedding is untyped vector; some M1 tests insert 4-dim vectors into docs. Prevents HNSW expression-cast failures on non-1024-dim test rows while matching 1024-dim queries in PostgresHybridSearchReadStore.",
      alternatives: "Alter retrieval.chunks.embedding column globally to vector(1024)",
      chosenImpact: "Reversible in a future migration if embedding becomes profile-typed.",
      alternativeImpact:
        "Fixing the column globally to vector(1024) breaks M1 4-dim test rows and prevents multi-dimension profiles (768-d code/api_specs) in M8/M9.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-M3-03",
      milestone: "M3",
      area: "Reranking / Testing",
      statement: "OnnxCrossEncoderRerankerTests use a fake ICrossEncoderScorer and temp-file SHA-256 fixtures; Reranker:Enabled defaults to false.",
      rationale:
        "CI/unit tests should not download HuggingFace weights. Keeps test runs fast, deterministic, and offline-capable; production mounts read-only weights via scripts/download-reranker-model.ps1.",
      alternatives: "Download HuggingFace ONNX weights during unit tests and enable reranker by default",
      chosenImpact: "Enable in Compose/prod via Hemou__Retrieval__Reranker__Enabled=true.",
      alternativeImpact:
        "Fetching external model weights in tests violates offline CI rules and causes slow, network-flaky test runs.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-M3-04",
      milestone: "M3",
      area: "Retrieval / Testing",
      statement:
        "AcM3_2 tests both (a) 100k chunks at 0.5% ACL selectivity (where Postgres's cost planner naturally picks the allowed_principals GIN bitmap scan, verified with 10/10 exact recall and 0 leaks, plus local EXPLAIN verifying ix_retrieval_chunks_docs_hnsw eligibility) and (b) 20k chunks at ~12.5% ACL selectivity where Postgres picks ix_retrieval_chunks_docs_hnsw naturally without planner flags (>= 9/10 recall and UsedExactFallback=true under tiny HnswMaxScanTuples).",
      rationale:
        "Postgres cost-based planner switches from HNSW to GIN bitmap scan at <1% selectivity. Verifies both extreme-selectivity exactness and natural HNSW iterative-scan + fallback behavior.",
      alternatives: "Force SET enable_bitmapscan = off in production queries or test only one selectivity tier",
      chosenImpact: "Test-only fixture shaping.",
      alternativeImpact:
        "Disabling bitmap scans in production degrades <1% selectivity performance, while testing only 0.5% selectivity leaves the iterative HNSW scan and fallback path unexercised.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-M3-05",
      milestone: "M3",
      area: "Contracts / Decision X1",
      statement:
        "IRetrievalProjectionWriter is extended for Decision X1 metadata sync (UpsertDocumentMetadataAsync, DeleteDocumentMetadataAsync).",
      rationale:
        "Lead decision L1: public contract change justified by Decision X1. Ensures retrieval.document_metadata commits atomically with knowledge.documents in the same UoW.",
      alternatives: "Synchronize retrieval.document_metadata asynchronously via post-commit domain events",
      chosenImpact: "Interface extension; all Knowledge mutation paths wired.",
      alternativeImpact:
        "Eventual post-commit sync creates a race window where structured metadata queries see stale or deleted revisions (violating Decision X1).",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-M3-06",
      milestone: "M3",
      area: "Persistence / Migrations",
      statement: "conversation schema tables live in migration 0006 alongside retrieval.document_metadata.",
      rationale: "Lead decision L2. Single cohesive M3 migration for DbUp.",
      alternatives: "Split into multiple separate migrations for retrieval metadata vs conversation tables",
      chosenImpact: "Additive schema; reversible via new migration.",
      alternativeImpact:
        "Splitting unnecessarily increases migration bookkeeping without changing schema independence.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-M3-07",
      milestone: "M3",
      area: "Benchmarking / Reranker",
      statement:
        "CpuBenchmark_RrfAndReranker_StaysWithinResourceBudget uses a fake ICrossEncoderScorer (native ONNX CPU/RSS calibration was not measured against real model weights); tagged [Trait(\"Category\", \"Benchmark\")] and runs in default dotnet test unless filtered.",
      rationale:
        "Real ONNX model weights are not downloaded in CI. Provides deterministic regression coverage of RRF + reranker orchestration; native CPU/RSS calibration must be measured with real weights in staging.",
      alternatives: "Commit 60+ MB quantized ONNX model binaries into git or skip benchmark automation completely",
      chosenImpact: "Run with --filter \"Category!=Benchmark\" to exclude, or measure natively with scripts/download-reranker-model.ps1.",
      alternativeImpact:
        "Committing model binaries bloats git history, whereas omitting the benchmark removes RRF/reranker orchestration regression checks.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-M3-08",
      milestone: "M3",
      area: "Persistence / Conversation",
      statement: "Message.Citations are persisted via IConversationRepository.SaveCitationsAsync in the shared UoW transaction.",
      rationale:
        "PersistenceSchemaConventionTests requires every EF entity type to have IEntityTypeConfiguration<T>. Keeps Citation as a pure Domain VO without EF shadow-key workarounds.",
      alternatives: "Map Citation as an EF owned entity with shadow keys",
      chosenImpact: "Reversible if Citation is later mapped as a separate EF entity.",
      alternativeImpact:
        "EF owned-entity shadow keys leak persistence structure into Domain or fail PersistenceSchemaConventionTests.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-M3-09",
      milestone: "M3",
      area: "Privacy / Structured Query",
      statement:
        "MetadataQueryAllowList excludes personal-data fields from structured query predicates; automated PII redaction across document text arrives in M6.",
      rationale:
        "FR-RET-6 structured queries. Restricts structured query predicates to non-PII engineering metadata; full PII redaction (NFR-PRIV-1) is scoped to M6.",
      alternatives: "Allow arbitrary metadata JSONB keys (or LLM-generated SQL) in structured queries",
      chosenImpact: "Reversible by adding fields to MetadataQueryAllowList.",
      alternativeImpact:
        "Exposing arbitrary metadata keys or LLM-generated SQL enables SQL injection and leaks IsPersonalData fields (inspector/engineer names).",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "A-M3-10",
      milestone: "M3",
      area: "Testing / Web E2E",
      statement: "M3 Playwright smoke tests (web/e2e/m3-cited-chat.spec.ts) run against stubbed API routes (page.route).",
      rationale:
        "Live Ollama/Postgres stack is not started during web/ unit/e2e CI. Verifies US-1/US-2/US-3 UI flows, citations, and preview drawer deterministically.",
      alternatives: "Require a full live Docker Compose + Ollama stack for every frontend Playwright run",
      chosenImpact: "Full-stack live Compose e2e deferred.",
      alternativeImpact:
        "Live LLM responses in browser e2e tests are slow on CPU and non-deterministic, causing flaky UI CI.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },

    // =========================================================================
    // Milestone M4 (LA-1 .. LA-16, B-1 .. B-2, C-1 .. C-2) — 20 items
    // =========================================================================
    {
      id: "LA-1",
      milestone: "M4",
      area: "API / Routes",
      statement:
        "Real API routes win over spec matrix paths (review stays /api/review/items; reprocess stays bulk POST /api/knowledge/documents/reprocess). Coordinator-approved.",
      rationale:
        "Spec table used illustrative paths differing from M1/M2 endpoints. Avoids breaking existing API contracts and frontend services.",
      alternatives: "Rename M1/M2 endpoints to match the illustrative M4 spec table (/api/knowledge/review-queue, etc.)",
      chosenImpact: "Documented in docs/security.md.",
      alternativeImpact:
        "Renaming live routes creates churn across Angular services, M1/M2 integration tests, and existing docs without security benefit.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-2",
      milestone: "M4",
      area: "API / Routes",
      statement:
        "GET /api/knowledge/documents/{id}/revisions is deferred; revision history is returned in GET /api/knowledge/documents/{id}. Coordinator-approved.",
      rationale:
        "Listed in spec matrix, but no M4 commit owns it and it does not exist on M3 base. Prevents unrequested endpoint scope expansion while preserving full revision history via document detail.",
      alternatives: "Add a new standalone /revisions endpoint in M4",
      chosenImpact: "Deferred to future milestone.",
      alternativeImpact:
        "Adding an unscheduled endpoint expands M4 scope and duplicates revision history already returned by document detail.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-3",
      milestone: "M4",
      area: "Security / Authz",
      statement: "GET /api/ingestion/jobs requires RequireAdmin.",
      rationale: "Existing list endpoint omitted from spec matrix. Matches POST /api/ingestion/jobs admin policy.",
      alternatives: "Allow RequireReader or RequireDocumentController to list all system ingestion jobs",
      chosenImpact: "Reversible via policy attribute.",
      alternativeImpact:
        "Exposing all source ingestion jobs to non-Admin roles leaks source paths and job states across organizational boundaries.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-4",
      milestone: "M4",
      area: "Testing / Auth",
      statement: "Non-Development API/Security tests use an in-memory RSA signing key rather than live Keycloak.",
      rationale:
        "Integration/security tests run fast and offline in CI. Keycloak realm JSON (hemou-realm.json) is validated separately by KeycloakRealmJsonTests and Compose demo smoke.",
      alternatives: "Boot a live Keycloak container via Testcontainers for every security/API test",
      chosenImpact: "Deterministic CI without Keycloak container overhead.",
      alternativeImpact:
        "Booting Keycloak in Testcontainers adds heavy JVM startup time and RAM pressure to the 4.8 GB local host.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-5",
      milestone: "M4",
      area: "Identity / Claims",
      statement:
        "Keycloak roles are realm roles via realm_access.roles mapped to HemouRole; groups map to group:{name}; sub maps to user:{sub}.",
      rationale:
        "Keycloak OIDC token structure. Keeps user:{sub} at AllPrincipals[0] so conversation owner_principal is strictly bound to OIDC sub.",
      alternatives: "Use client-level resource_access roles or email/preferred_username as conversation owner_principal",
      chosenImpact: "Reversible in KeycloakJwtClaimsHelper / HttpContextCurrentUserAccessor.",
      alternativeImpact:
        "Using mutable email or username claims breaks conversation ownership stability if a user's email/display name changes.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-6",
      milestone: "M4",
      area: "Tools / Token Forwarding",
      statement:
        "Demo token forwarding defaults to PassThrough (MockInternalApi explicitly accepts hemou-api); Rfc8693TokenExchangeStrategy is implemented and unit-tested.",
      rationale:
        "Simplifies local Keycloak demo while preserving RFC 8693 readiness. Both strategies keep ValidateAudience = true; never disables audience checks.",
      alternatives: "Disable audience validation on MockInternalApi or forward a shared client-credentials service account",
      chosenImpact: "Switch via Hemou:Tools:TokenForwardingMode=Rfc8693.",
      alternativeImpact:
        "Disabling audience checks weakens token binding, and service-account calls create a confused-deputy privilege escalation.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-7",
      milestone: "M4",
      area: "AI / Model",
      statement: "Default Ollama chat model remains llama3.2:3b.",
      rationale: "qwen3.5:4b is optional if RAM budget permits. Fits the 4.8 GB CPU-only Compose budget.",
      alternatives: "Switch default chat model to qwen3.5:4b or larger 7B/8B models",
      chosenImpact: "Configurable via HEMOU_AI_CHAT_MODEL.",
      alternativeImpact:
        "Larger default models exceed the 4.8 GB Docker RAM ceiling alongside PostgreSQL, Keycloak, and qwen3-embedding:0.6b.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-8",
      milestone: "M4",
      area: "AI / Portability",
      statement:
        "GitHubCopilotChatAdapter is a disabled-by-default seam (ICopilotSdkChatBridge + NotConfiguredCopilotChatBridge).",
      rationale:
        "No Copilot SDK NuGet package is referenced; Ollama remains default. Zero network calls in tests; ready to wire SDK bridge later with built-in tools disabled.",
      alternatives: "Take an unverified preview Copilot SDK package dependency directly in Infrastructure",
      chosenImpact: "Switch via Hemou:Ai:ChatProvider=GitHubCopilot.",
      alternativeImpact:
        "Pulling an unverified or commercial preview SDK risks license, stability, and offline-test failures.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-9",
      milestone: "M4",
      area: "Documentation / ERD",
      statement: "docs/db/erd.md is not created in M4.",
      rationale: "File is absent on M3 base. Persistent Neon ERD session owns docs/db/erd.md post-audit.",
      alternatives: "Author and edit docs/db/erd.md directly inside the M4 coding branch",
      chosenImpact: "Synced after M4 audit.",
      alternativeImpact:
        "Editing docs/db/erd.md inside milestone feature branches creates merge conflicts with the dedicated persistent ERD maintainer.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-10",
      milestone: "M4",
      area: "Security / Least Privilege",
      statement: "Admin does not bypass document ACLs on content reads (404 Not Found until explicit override).",
      rationale:
        "Spec rule for least privilege. Prevents silent admin access to restricted content; explicit overrides are audited.",
      alternatives: "Grant Admin implicit read access to all documents across all sources",
      chosenImpact: "Enforced by SQL ACL pre-filters.",
      alternativeImpact:
        "Implicit Admin bypass allows silent un-audited reading of confidential engineering/HR documents.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-11",
      milestone: "M4",
      area: "Ingestion / Upload ACL",
      statement:
        "Uploaded document initial ACL = UploadDefaultPrincipals union uploader user:{sub} (or role:DocumentController + user:{sub} when empty).",
      rationale:
        "POST /api/ingestion/uploads needs non-empty allowed_principals. Ensures uploader can track and read their upload without leaking to unrelated users.",
      alternatives: "Default uploaded documents to public/all-readers ACL or empty allowed_principals",
      chosenImpact: "Configurable via Hemou:Ingestion:UploadDefaultPrincipals.",
      alternativeImpact:
        "Public defaults leak newly uploaded sensitive specs to every Reader, while empty ACLs fail ingestion invariants and lock out the uploader.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-12",
      milestone: "M4",
      area: "Identity / Keycloak",
      statement:
        "Keycloak pinned to 26.1.4 (Apache-2.0) with explicit built-in scopes (basic, roles, profile, email) in hemou-realm.json.",
      rationale:
        "Custom clientScopes in Keycloak 26 suppresses default scopes (sub / realm_access.roles). Verified by KeycloakRealmJsonTests.",
      alternatives: "Use latest mutable tag or declare only custom scopes without built-in Keycloak scopes",
      chosenImpact: "Update HEMOU_KEYCLOAK_IMAGE_TAG to upgrade.",
      alternativeImpact:
        "Omitting built-in scopes causes Keycloak 26 tokens to lack sub or realm_access.roles, breaking RBAC and user ownership.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-13",
      milestone: "M4",
      area: "Persistence / Migrations",
      statement:
        "Migrations 0007_upload_jobs_and_creator.sql (created_by, target_document_id, partial unique index excluding SingleDocument) and 0008_document_acl_overrides.sql (acl_overridden, acl_overridden_by, acl_overridden_at).",
      rationale:
        "Upload job ownership, concurrent uploads, and persistent ACL overrides across FullSync/Reprocess. Preserves AclOverrideRule across re-ingestion and allows upload docs to reprocess via SingleDocument.",
      alternatives: "Overwrite ACLs from source config on every reprocess and enforce one active job globally including uploads",
      chosenImpact: "Additive schema migrations.",
      alternativeImpact:
        "Reprocessing would silently erase admin ACL overrides, and concurrent user uploads would collide with source-wide unique job locks.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-14",
      milestone: "M4",
      area: "Security / Rate Limit",
      statement: "SlidingWindowUserToolRateLimiter is in-memory per instance, keyed by sub.",
      rationale: "Single-instance M4 deployment. Prevents per-user tool abuse before HTTP calls; distributed limiter deferred to M11.",
      alternatives: "Require Redis in M4 for distributed rate limiting",
      chosenImpact: "Replace IUserToolRateLimiter with Redis in M11.",
      alternativeImpact:
        "Adding Redis in M4 increases Compose memory footprint and ops complexity before multi-instance scaling is even needed.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-15",
      milestone: "M4",
      area: "Security / Prompt Injection",
      statement:
        "Per-call random nonce <untrusted_source nonce=\"...\"> delimiters wrap both retrieved chunks and tool outputs, escaping < and nonce strings.",
      rationale: "Prompt-injection mitigation (FR-TOOL-3). Prevents injected tool data from closing delimiter tags.",
      alternatives: "Use static XML tags like <tool_output> without nonce or escaping",
      chosenImpact: "Enforced in RagPromptBuilder and StreamChatReplyHandler.",
      alternativeImpact:
        "Static delimiters are trivial to spoof via </tool_output> inside malicious internal API strings or document text.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "LA-16",
      milestone: "M4",
      area: "Tools / Validation",
      statement:
        "LLM proposes tool calls via FunctionCallContent; malformed/invalid args are rejected by pure BCL System.Text.Json JsonSchemaToolArgumentValidator (no external schema dependency) and emit a failed tool_call SSE event without crashing the stream.",
      rationale: "Deterministic, safe tool execution. Never throws 500 on malformed tool arguments.",
      alternatives: "Use JsonSchema.Net (transitive OSMFEULA commercial license) or pass unvalidated LLM JSON straight to HTTP",
      chosenImpact: "Enforced in InvokeReadToolHandler and StreamChatReplyHandler.",
      alternativeImpact:
        "JsonSchema.Net pulls an OSMFEULA commercial license, while skipping validation lets malformed LLM arguments hit internal APIs or crash the SSE stream.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "B-1",
      milestone: "M4",
      area: "AI / Chat Bridge",
      statement: "ICopilotSdkChatBridge + NotConfiguredCopilotChatBridge shipped as the GitHubCopilot chat-only seam.",
      rationale: "Same as LA-8 (no Copilot SDK package installed). Keeps Hemou.Infrastructure free of unverified dependencies.",
      alternatives: "Omit the provider seam entirely until the SDK ships",
      chosenImpact: "Implement ICopilotSdkChatBridge when SDK is added.",
      alternativeImpact:
        "Deferring the seam delays architectural verification of chat-only, tools-disabled, per-user token boundaries.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "B-2",
      milestone: "M4",
      area: "Architecture / Identity",
      statement: "ICurrentUserAccessor and IUserTokenAccessor live in Hemou.Application.Identity.Contracts with GetCurrentUserSubject().",
      rationale:
        "Workflow needs user sub and bearer token without violating BoundedContextIsolationTests. Keeps Workflow isolated from Identity Domain/Infrastructure.",
      alternatives: "Inject HttpContextAccessor directly inside Workflow Application handlers",
      chosenImpact: "Enforced by architecture tests.",
      alternativeImpact:
        "Injecting ASP.NET HttpContextAccessor into Application breaks clean-architecture layer boundaries and couples Workflow to HTTP transport.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "C-1",
      milestone: "M4",
      area: "Web / OIDC & SSE",
      statement:
        "Angular OIDC uses angular-auth-oidc-client 22.0.3 (MIT) with PKCE S256; AuthService extracts realm_access.roles from JWT/userData and ChatStreamService attaches Authorization: Bearer via fetch().",
      rationale:
        "Native EventSource cannot send headers; query-string tokens are forbidden. Supports 401 single-refresh + reconnect and re-login prompt.",
      alternatives: "Use native browser EventSource with ?access_token=... query parameter",
      chosenImpact: "Verified by Vitest and Playwright.",
      alternativeImpact:
        "Query-string tokens leak bearer JWTs into reverse-proxy access logs, browser history, and Referer headers.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "C-2",
      milestone: "M4",
      area: "Testing / Web E2E",
      statement:
        "m4-auth-upload-sse.spec.ts Playwright test uses mocked RS256 OIDC endpoints and API route interception; live Compose e2e is provided via scripts/demo.ps1 / scripts/demo.sh.",
      rationale:
        "Keeps web/ CI fast and offline without Docker Keycloak. Verifies PKCE callback, upload smoke, tool badge, and SSE Authorization: Bearer header in Chromium.",
      alternatives: "Spin up live Keycloak + Postgres + Ollama for every Playwright CI run",
      chosenImpact: "Run scripts/demo.ps1 for live Keycloak + Ollama + MockInternalApi verification.",
      alternativeImpact:
        "Requiring full Docker Compose for Playwright frontend tests fails in constrained CI runners and slows feedback loops.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },

    // =========================================================================
    // Milestone M5 (M5-A1 .. M5-A20) — 20 items
    // =========================================================================
    {
      id: "M5-A1",
      milestone: "M5",
      area: "Mock API / Routes",
      statement:
        "Mock write routes follow M4 convention (POST /change-requests, PATCH /work-orders/{id}, GET /work-orders/{id}) rather than /api/....",
      rationale: "Consistency with existing GET routes and MockInternalApiClient.",
      alternatives: "Prefix M5 Mock Internal API routes with /api/... while M4 GET routes remain unprefixed",
      chosenImpact: "No route-prefix churn.",
      alternativeImpact:
        "Inconsistent route prefixes across read vs write tools complicate MockInternalApiClient and test assertions.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A2",
      milestone: "M5",
      area: "Mock API / Persistence",
      statement:
        "Durable Mock store uses Microsoft.Data.Sqlite (10.0.15, MIT; bumped from 10.0.0 to avoid NU1903 GHSA-2m69-gcr7-jv3q on SQLitePCLRaw.lib.e_sqlite3 2.1.11), seeded from MockEnterpriseCatalog on first run; mutation + idempotency commit in a single transaction.",
      rationale: "Atomic mutation + idempotency across Mock restarts without an extra container.",
      alternatives: "In-memory dictionary in MockInternalApi or a second dedicated Postgres database",
      chosenImpact: "Single-node SQLite file (MockInternalApi:Storage:DatabasePath).",
      alternativeImpact:
        "An in-memory store loses idempotency records on MockInternalApi restart (breaking crash-recovery tests), while a second Postgres instance wastes container RAM.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A3",
      milestone: "M5",
      area: "Architecture / Workflows",
      statement: "Microsoft.Agents.AI.Workflows (1.28.0, MIT) is referenced only in Hemou.Infrastructure behind IWorkflowRunner.",
      rationale: "Preserves Domain purity and decouples Application from preview/fast-moving AF APIs.",
      alternatives: "Reference Microsoft.Agents.AI.Workflows directly in Hemou.Domain or Hemou.Application",
      chosenImpact: "Zero AF types in Domain/Application.",
      alternativeImpact:
        "Leaking Agent Framework types into Domain/Application violates clean-architecture purity and couples business invariants to preview SDK churn.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A4",
      milestone: "M5",
      area: "Security / Recovery",
      statement:
        "Startup recovery (WorkflowStartupRecoveryHostedService) never auto-dispatches: DispatchPending -> AwaitingReauthorization.",
      rationale: "Zero bearer/refresh tokens are persisted, so background dispatch is impossible and unsafe.",
      alternatives: "Persist Approver bearer or offline refresh tokens in PostgreSQL to auto-retry writes on startup",
      chosenImpact: "Requires explicit Approver reauthorization; Mock idempotency makes replay safe.",
      alternativeImpact:
        "Storing bearer or refresh tokens in PostgreSQL creates a high-value credential-exfiltration target at rest and violates M5 security invariants.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A5",
      milestone: "M5",
      area: "Concurrency / Approvals",
      statement:
        "Atomic claim uses conditional SQL UPDATE on status + row_version (TryClaimAsync); loser gets 409 Conflict. EfApprovalRequestRepository.UpdateAsync maps DbUpdateConcurrencyException to ConcurrencyConflictException (409).",
      rationale: "Postgres-native optimistic concurrency without distributed locks or outbox (M6).",
      alternatives: "Check status in C# and call SaveChangesAsync without row_version concurrency tokens",
      chosenImpact: "Concurrent decision/reject/edit races fail cleanly with 409.",
      alternativeImpact:
        "Without atomic conditional claim + row_version fencing, two concurrent Approve clicks can both pass checks and double-execute the write tool.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A6",
      milestone: "M5",
      area: "Realtime / SSE",
      statement:
        "SSE fan-out uses in-process InMemoryApprovalEventBroadcaster + bounded 256-event Last-Event-ID replay buffer.",
      rationale: "Meets single-instance real-time push without Redis/SignalR.",
      alternatives: "Adopt SignalR or require Redis Pub/Sub in M5",
      chosenImpact: "Single-instance only; events lost across API restarts.",
      alternativeImpact:
        "SignalR violates the SSE-only server-to-client decision, and Redis adds extra container overhead before multi-instance deployment.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A7",
      milestone: "M5",
      area: "Security / Authz",
      statement:
        "Approver read/decide access requires Approver/Admin role AND tool write scope in caller token AND document ACL on all involved_document_ids.",
      rationale: "Reuses M4 ACLs and scopes without bypassing document security.",
      alternatives: "Allow any Approver role holder to read and approve all requests regardless of document ACL or write scope",
      chosenImpact: "Approvers without doc ACL or write scope are denied.",
      alternativeImpact:
        "Role-only checks leak confidential document excerpts/diffs to restricted Approvers and allow writes without downstream scopes.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A8",
      milestone: "M5",
      area: "Integrity / Idempotency",
      statement:
        "payload_hash = SHA-256 hex of canonical sorted-key JSON {operation, target, finalArgs} via shared PayloadHasher (Hemou.SharedKernel).",
      rationale: "Deterministic, key-order independent, edit-sensitive.",
      alternatives: "Hash raw unsorted JSON strings or ignore args when checking Idempotency-Key reuse",
      chosenImpact: "Conflicting Idempotency-Key reuse returns 422.",
      alternativeImpact:
        "Unsorted JSON hashes cause false 422 mismatches on serialization key reordering, while ignoring args lets tampered payloads hijack an existing key.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A9",
      milestone: "M5",
      area: "Mock API / Concurrency",
      statement:
        "Strong ETag \"v{n}\" on Mock GET/write responses; missing If-Match on PATCH -> 428; create has targetVersionETag = null.",
      rationale: "RFC 9110 / 6585 optimistic concurrency.",
      alternatives: "Allow PATCH updates without If-Match preconditions",
      chosenImpact: "Stale If-Match returns 412 -> ReconfirmationRequired.",
      alternativeImpact:
        "Omitting If-Match allows an Approver to silently overwrite concurrent modifications made to a work order since draft time.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A10",
      milestone: "M5",
      area: "Configuration",
      statement:
        "Defaults: EnforceSeparationOfDuties=true, ApprovalExpiryMinutes=60, MinRemainingTokenLifetimeSeconds=60, ExpirySweepIntervalSeconds=60, MaxStepsPerRun=10.",
      rationale: "Secure by default; validated on startup via WorkflowsOptions.",
      alternatives: "Default EnforceSeparationOfDuties to false or leave approval expiry unbounded",
      chosenImpact: "All thresholds configurable via Hemou:Workflows:*.",
      alternativeImpact:
        "Insecure defaults permit self-approval and indefinite stale approvals if operators forget to configure workflow settings.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A11",
      milestone: "M5",
      area: "Testing / Web E2E",
      statement:
        "US-5 Playwright e2e (web/e2e/us5-change-request.spec.ts) uses setupMockOidc + deterministic API/SSE route stubs matching M3/M4 e2e.",
      rationale: "Small local LLM tool-calling is non-deterministic in headless browser CI.",
      alternatives: "Run US-5 Playwright e2e against live Ollama llama3.2:3b tool calling in CI",
      chosenImpact: "Deterministic two-context Engineer + Approver e2e.",
      alternativeImpact:
        "Small 3B CPU models occasionally emit inconsistent tool arguments or slow responses, causing flaky UI e2e tests.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A12",
      milestone: "M5",
      area: "Persistence / Migrations",
      statement:
        "Single DbUp migration 0009_workflows_and_approvals.sql creates workflow schema (workflow_runs, workflow_steps, approval_requests).",
      rationale: "Keeps M5 schema atomic and within spec budget.",
      alternatives: "Split workflow tables into 3+ separate migration files",
      chosenImpact: "Additive migration.",
      alternativeImpact:
        "Splitting tightly coupled workflow/approval FKs across multiple files adds migration clutter without benefit.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A13",
      milestone: "M5",
      area: "Documentation / ERD",
      statement: "docs/db/erd.md is owned by the persistent Neon ERD session and not edited in M5.",
      rationale: "Prevents merge conflicts with automated ERD sync.",
      alternatives: "Manually update docs/db/erd.md inside the M5 feature branch",
      chosenImpact: "ERD updated post-audit.",
      alternativeImpact:
        "Concurrent manual edits conflict with the persistent Neon ERD session's schema sync.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A14",
      milestone: "M5",
      area: "Architecture / ACL",
      statement:
        "ACL filtering on ListApprovalsQuery / GetApprovalDetailQuery / GetWorkflowRunQuery is enforced via IDocumentAclChecker post-filter (no cross-context SQL joins); unauthorized detail returns 404.",
      rationale:
        "Preserves BoundedContextIsolationTests (Workflow never depends on Knowledge or Retrieval).",
      alternatives: "Join workflow.approval_requests directly to knowledge.documents in Dapper queries",
      chosenImpact: "Over-fetch/pagination trade-off on large approval lists.",
      alternativeImpact:
        "Cross-context SQL joins violate bounded-context isolation and fail automated architecture tests.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A15",
      milestone: "M5",
      area: "Workflows / Checkpoints",
      statement:
        "Resolved: AgentFrameworkWorkflowRunner uses a 2-executor + RequestPort graph (DraftStepExecutor -> RequestPort(\"approval\") -> CompleteStepExecutor), persisting the AF ICheckpointStore<JsonElement> state in serialized_agent_state (with raw JSON strings so Postgres jsonb preserves $type metadata) and restoring via InProcessExecution.ResumeStreamingAsync + SendResponseAsync.",
      rationale:
        "RunStreamingAsync pausing at RequestInfoEvent + SuperStepCompletedEvent produces a genuine resumable AF checkpoint across fresh DI hosts.",
      alternatives: "Hand-rolled state persistence bypassing Microsoft Agent Framework checkpointing",
      chosenImpact: "True AF pause/resume verified with Postgres Testcontainers.",
      alternativeImpact:
        "Skipping Agent Framework checkpoints fails FR-WF-1 genuine pause/resume and prevents extending multi-step AF graphs cleanly.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A16",
      milestone: "M5",
      area: "Security / Concurrency",
      statement:
        "All decision (Approve, EditAndApprove, Confirm, Reject) and Reauthorize requests bind to ExpectedRowVersion and ExpectedPayloadHash; mismatches return 409 workflow.stale_confirmation with the refreshed ApprovalDetailDto.",
      rationale: "Prevents stale client confirmations from executing another approver's unseen edits.",
      alternatives: "Execute Approve/Confirm using only the approval ID without binding ExpectedPayloadHash or ExpectedRowVersion",
      chosenImpact: "UI re-renders refreshed diff and requires explicit re-confirmation.",
      alternativeImpact:
        "Unbound decisions let a race with EditAndApprove or target drift execute mutated arguments that the approving human never reviewed.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A17",
      milestone: "M5",
      area: "Workflows / Expiry",
      statement:
        "dispatch_attempted_at distinguishes never-dispatched AwaitingReauthorization (subject to ExpiresAtUtc and expiry sweep) from already-dispatched requests (eligible for post-expiry idempotent outcome reconciliation).",
      rationale: "Prevents initiating a first write after the approval deadline while preserving safe recovery after lost HTTP responses.",
      alternatives: "Allow any AwaitingReauthorization request to dispatch past ExpiresAtUtc, or block all post-expiry reconciliation",
      chosenImpact: "Requires migration 0009 dispatch_attempted_at column.",
      alternativeImpact:
        "Allowing first dispatch past expiry breaks approval deadlines; blocking reconciliation strands already-executed remote mutations in AwaitingReauthorization.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A18",
      milestone: "M5",
      area: "Audit / Events",
      statement:
        "StartWorkflowHandler, DecideApprovalHandler, and ReauthorizeApprovalHandler explicitly publish DomainEventNotifications and redacted ApprovalDecisionAudited notifications via IPublisher after persistence (no DB txn held across HTTP).",
      rationale: "Workflow commands are not ITransactionalCommand, so UnitOfWorkBehavior does not auto-dispatch domain events.",
      alternatives: "Implement ITransactionalCommand on workflow handlers and hold DB transactions open across external HTTP writes",
      chosenImpact: "Structured audit logs emitted without long DB transactions; durable outbox arrives in M6.",
      alternativeImpact:
        "Holding a PostgreSQL transaction open during external MockInternalApi HTTP calls risks connection-pool exhaustion and lock contention.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A19",
      milestone: "M5",
      area: "Security / Realtime",
      statement:
        "GET /api/approvals/stream links a CancellationTokenSource to the bearer JWT exp and re-checks remaining lifetime before every live/replayed write; Angular ApprovalRealtimeService reconnects with a refreshed token.",
      rationale: "Prevents open SSE connections from outliving JWT expiration.",
      alternatives: "Validate the JWT only once during SSE handshake and leave the stream open indefinitely",
      chosenImpact: "Short-lived tokens terminate cleanly at exp.",
      alternativeImpact:
        "Unbounded SSE streams keep delivering sensitive approval diffs to sessions whose OIDC tokens were revoked or expired.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M5-A20",
      milestone: "M5",
      area: "Identity / Web",
      statement:
        "Frontend OIDC environments (environment.ts, environment.development.ts) request optional write scopes (workorders:write, changerequests:write), while Keycloak scopeMappings restrict them to Approver/Admin; web/package.json overrides cross-spawn to ^7.1.0 (7.1.2, MIT).",
      rationale:
        "Enables real Keycloak Approver logins for US-5 and resolves inherited cross-spawn GHSA-ghv9-86vm-4v8m without downgrading Angular.",
      alternatives: "Downgrade Angular CLI or omit write scopes from frontend OIDC configuration",
      chosenImpact: "Zero Angular downgrade; 51/51 Vitest + 4/4 Playwright green.",
      alternativeImpact:
        "Omitting optional write scopes prevents real Approver UI logins from executing US-5, while ignoring cross-spawn leaves a known security advisory in npm dependencies.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },

    // =========================================================================
    // Milestone M6 (M6-A1 .. M6-A5) — 5 items
    // =========================================================================
    {
      id: "M6-A1",
      milestone: "M6",
      area: "Audit/Sequence",
      statement:
        "audit.audit_entries.sequence_number uses explicit head + 1 under pg_advisory_xact_lock instead of BIGSERIAL (ADR 0010).",
      rationale: "BIGSERIAL gaps on rollback would make deletion detection ambiguous.",
      alternatives: "BIGSERIAL",
      chosenImpact: "Strictly contiguous 0..N chain from genesis.",
      alternativeImpact:
        "BIGSERIAL leaves permanent sequence gaps whenever a transaction rolls back, making it impossible to distinguish normal rollbacks from deleted audit rows.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M6-A2",
      milestone: "M6",
      area: "Audit/Authz",
      statement:
        "Audit and Evaluation endpoints require Admin (RequireAdmin); Auditor role is omitted from v1 to avoid unseeded drift from FR-ID-2.",
      rationale: "Matches Keycloak v1 role catalogue (Reader, Engineer, DocumentController, Approver, Admin).",
      alternatives: "Add unseeded Auditor role",
      chosenImpact: "Non-Admin roles receive 403.",
      alternativeImpact:
        "Introducing an unseeded Auditor role causes drift from FR-ID-2 and breaks realm/RBAC parity tests.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M6-A3",
      milestone: "M6",
      area: "Observability",
      statement:
        "Pinned OTel GenAI semconv v1.36.0 (experimental) via Microsoft.Extensions.AI 11.0.1 UseOpenTelemetry(), CaptureGenAiContent=false default, plus SensitiveDataScrubbingProcessor and SensitiveLogScrubbingProcessor.",
      rationale:
        "Zero prompt/document/JWT leakage in telemetry; new OTel SDK/exporter/instrumentation packages are 1.21.0 (Apache-2.0), with OpenTelemetry.Api 1.18.0 resolving transitively in Infrastructure/tests.",
      alternatives: "Custom ActivitySource",
      chosenImpact: "Ready for Collector / Aspire Dashboard.",
      alternativeImpact:
        "A custom ActivitySource misses standardized OTel GenAI semantic attributes and breaks out-of-the-box Aspire Dashboard AI telemetry views.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M6-A4",
      milestone: "M6",
      area: "Evaluation",
      statement:
        "eval/golden-dataset.json (52 questions) + eval/fixtures/frozen-embeddings.json + eval/fixtures/m2-sample-spec.pdf; Unmeasured never reported as Passed; llama3.2:3b rubric judge marked Diagnostic.",
      rationale: "Deterministic PR eval-smoke CI gate without Ollama.",
      alternatives: "Live LLM in PR CI",
      chosenImpact: "Fast, reproducible quality gate.",
      alternativeImpact:
        "Running a live LLM inside PR CI introduces multi-minute CPU timeouts and non-deterministic judge variance on every commit.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M6-A5",
      milestone: "M6",
      area: "Licensing",
      statement:
        "Inherited permissive licenses in NuGet/npm lockfiles (PostgreSQL, BlueOak-1.0.0, MIT-0, CC0-1.0, CC-BY-3.0, CC-BY-4.0; zero AGPL/commercial) are approved alongside MIT/Apache-2.0/BSD/ISC.",
      rationale:
        "Npgsql (PostgreSQL) and web/package-lock.json (unchanged in M6) carry these permissive OSI/creative-commons licenses.",
      alternatives: "Replace Npgsql or rewrite lockfile",
      chosenImpact: "Full dependency inventory remains compliant.",
      alternativeImpact:
        "Replacing Npgsql or rewriting unrelated npm lockfiles is infeasible and offers zero compliance gain since all listed licenses are permissive.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },

    // =========================================================================
    // Milestone M7 (M7-A1 .. M7-A4) — 4 items
    // =========================================================================
    {
      id: "M7-A1",
      milestone: "M7",
      area: "Licensing / Parsing",
      statement:
        "Permissive-license-only policy (MIT, Apache-2.0, BSD, MS-PL) enforced for active parsers; .msg files are stored at L0 (not parsed) because the only .msg reader pulled MPL-licensed transitive dependencies (OpenMcdf MPL-2.0 / UTF.Unknown MPL-1.1), unless an explicit exception is approved.",
      rationale: "Zero copyleft risk in core parsing pipeline (ADR 0011).",
      alternatives: "Parse .msg with MsgReader",
      chosenImpact: ".msg attachments remain safely downloadable at L0.",
      alternativeImpact:
        "Bundling MsgReader introduces weak-copyleft MPL-2.0/MPL-1.1 transitive dependencies into the parsing worker, violating the permissive-only license policy.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M7-A2",
      milestone: "M7",
      area: "Storage",
      statement:
        "M7 reuses M1's S3BlobStore and Hemou:BlobStore configuration on SeaweedFS (Apache-2.0, --profile s3); MinIO (AGPL-3.0) is never used.",
      rationale: "Avoids duplicate storage abstractions and AGPL dependencies.",
      alternatives: "New storage adapter; MinIO",
      chosenImpact: "Zero code changes to swap LocalFS <-> S3.",
      alternativeImpact:
        "MinIO violates the permissive-only container policy (AGPL-3.0), while building a second storage adapter duplicates tested M1 code.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M7-A3",
      milestone: "M7",
      area: "Admin UI",
      statement:
        "/admin is lazy-loaded via loadComponent and guarded by roleGuard(['Admin']), integrating with M6 /audit and /evaluation links; AI provider secrets are write-only secretRef names (hasSecret badge only).",
      rationale: "Prevents unauthorized bundle loading and secret exposure in browser DevTools.",
      alternatives: "Eagerly loaded admin routes",
      chosenImpact: "Non-Admin users cannot access /admin.",
      alternativeImpact:
        "Eagerly loading /admin bundles increases initial SPA payload for all users and exposes admin route components before role checks.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M7-A4",
      milestone: "M7",
      area: "Security Docs",
      statement:
        "M7 backend Phase B security test class names not yet finalized during parallel development were marked TBD-verify in docs/security.md and reconciled by the M7 Lead at the merge gate to the real test classes (SecurityHeadersAndRateLimitTests, AdminEndpointsTests, PromptInjectionRedTeamTests, AdminOutboxTransactionTests, ResilienceAndCachingTests).",
      rationale: "Parallel Stream 1 (frontend/docs) & Stream 2 (backend) execution.",
      alternatives: "Omit test names",
      chosenImpact: "Lead reconciles exact xUnit test names at merge gate.",
      alternativeImpact:
        "Omitting test class cross-references leaves docs/security.md unlinked from executable security evidence; guessing names prematurely causes doc drift.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },

    // =========================================================================
    // Milestone M8 (M8-A1 .. M8-A6) — 6 items
    // =========================================================================
    {
      id: "M8-A1",
      milestone: "M8",
      area: "SoftwareKnowledge / Git",
      statement:
        "GitRepositoryConnector uses a hardened bounded git CLI subprocess (hooks/filters/LFS/submodules/credential helpers disabled, global/system config ignored, bare repo git cat-file --batch, partial fetch with bounded fallback, quotas/deadlines) instead of LibGit2Sharp.",
      rationale:
        "Full control over partial-fetch flags, process timeouts, and untrusted-repo isolation without native libgit2 binding issues.",
      alternatives: "LibGit2Sharp",
      chosenImpact: "Requires git CLI on host; security invariants covered in Hemou.Security.Tests.",
      alternativeImpact:
        "LibGit2Sharp lacks native partial-fetch flexibility and introduces native libgit2 ABI/memory management risks across container platforms.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M8-A2",
      milestone: "M8",
      area: "Security / Testing",
      statement:
        "Track B malicious-repository and repository-ACL leak tests live in Hemou.Security.Tests alongside existing M4/M7 security suites.",
      rationale: "Consolidates all security regression gates in one test project.",
      alternatives: "Separate SoftwareKnowledge.Security.Tests assembly",
      chosenImpact: "Single security test command covers both Track A and Track B.",
      alternativeImpact:
        "Splitting into a separate assembly fragments CI security gates and risks missing Track B suites during security sweeps.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M8-A3",
      milestone: "M8",
      area: "Events / Contracts",
      statement:
        "Outbox integration events between SoftwareKnowledge and Retrieval are named CodeUnitIndexedV1, CodeUnitRemovedV1, and RepositoryAclChangedV1 (replacing the earlier draft name CodeUnitReadyForIndexing).",
      rationale: "Versioned V1 event contracts match M6 outbox conventions and distinguish index/remove/ACL-only propagation.",
      alternatives: "CodeUnitReadyForIndexing",
      chosenImpact: "docs/domain-model.md updated to match.",
      alternativeImpact:
        "A single unversioned event conflates removals and ACL-only updates with full re-indexing and breaks M6 V1 outbox naming conventions.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M8-A4",
      milestone: "M8",
      area: "Retrieval / Code Profile",
      statement:
        "code index profile supports its own embedding model and dimensions (e.g., 768 dims vs docs 1024 dims) with strict per-profile dimension isolation on both index and query.",
      rationale:
        "Code-specialized embedding models often use 768 dimensions while docs uses qwen3-embedding:0.6b (1024).",
      alternatives: "Force single global dimension",
      chosenImpact: "Mixed-profile queries and indexing enforce profile-specific vector lengths.",
      alternativeImpact:
        "Forcing one global dimension prevents using 768-dim code models or corrupts vector similarity indexes across profiles.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M8-A5",
      milestone: "M8",
      area: "Storage / Snapshots",
      statement:
        "Offline immutable commit snapshots are stored under Hemou:CodeKnowledge:SnapshotRoot outside the Knowledge blob store.",
      rationale:
        "Keeps SoftwareKnowledge independent of Knowledge tables/stores and preserves repo/path:Lx-Ly@commit previews after file edits or deletions.",
      alternatives: "Store snapshots in knowledge.blobs",
      chosenImpact: "Snapshot cleanup/retention managed independently by SoftwareKnowledge.",
      alternativeImpact:
        "Writing snapshots into knowledge.blobs couples SoftwareKnowledge lifecycle and GC to Knowledge tables.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M8-A6",
      milestone: "M8",
      area: "Retrieval / ACL Ordering",
      statement:
        "Code chunk ACLs are guarded by a monotonic repository acl_version carried in CodeUnitIndexedV1/RepositoryAclChangedV1 and tracked in retrieval.code_repository_acls; stale events never downgrade the latest applied ACL.",
      rationale:
        "Outbox delivery is at-least-once and may reorder retries, so a delayed index event must not restore a revoked principal.",
      alternatives: "Trust per-event AllowedPrincipals snapshots",
      chosenImpact: "One extra projection table in retrieval; no cross-schema FK.",
      alternativeImpact:
        "Blindly applying outbox event snapshots lets an out-of-order retry of an older CodeUnitIndexedV1 resurrect revoked principals.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },

    // =========================================================================
    // Milestone M9 (M9-A1 .. M9-A23) — 23 items
    // =========================================================================
    {
      id: "M9-A1",
      milestone: "M9",
      area: "Licensing / Contract parsers",
      statement:
        "Contract parser packages are pinned to exact versions in Hemou.Infrastructure.csproj; full transitive closure verified: Microsoft.OpenApi 2.13.1 (MIT), Microsoft.OpenApi.YamlReader 2.13.1 (MIT), SharpYaml 2.1.5 (MIT), ByteBard.AsyncAPI.NET.Readers 4.0.0 (Apache-2.0), ByteBard.AsyncAPI.NET 4.0.0 (Apache-2.0), YamlDotNet 13.0.1 (MIT), protobuf-net.Reflection 3.4.51 (Apache-2.0), protobuf-net.Core 3.4.51 (Apache-2.0).",
      rationale:
        "M9 spec requires pinned, permissively licensed parsers; zero AGPL/GPL/MPL/commercial packages were introduced. Microsoft.OpenApi stays on 2.x; ByteBard.AsyncAPI.NET 4.0.0 reads AsyncAPI 2.x and 3.x.",
      alternatives: "Microsoft.OpenApi.Readers 1.x; Microsoft.OpenApi 3.x; Google.Protobuf (runtime, not a .proto source parser)",
      chosenImpact: "License inventory remains MIT/Apache-2.0 only.",
      alternativeImpact:
        "Legacy 1.x lacks OpenAPI 3.1 support, 3.x falls outside the mandated v2 support matrix, and Google.Protobuf cannot parse .proto source files directly.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A2",
      milestone: "M9",
      area: "Detection / Contracts",
      statement:
        "Contract files are detected inside SoftwareKnowledge (ApiContractFileDetector: .proto, or .yaml/.yml/.json whose root declares an openapi or asyncapi key; versions outside OpenAPI 3.0/3.1 and AsyncAPI 2.x/3.x are reported as Unsupported by the parsers) instead of registering detectors in Knowledge FormatRegistry.",
      rationale:
        "Contracts come only from synced repositories; registering in FormatRegistry would route them through the document ingestion pipeline (ParseWorker), which M9 must not touch.",
      alternatives: "Register OpenAPI/AsyncAPI/Proto detectors in FormatRegistry",
      chosenImpact: "Uploaded documents that happen to be specs are still indexed as plain docs.",
      alternativeImpact:
        "Routing repository specs through FormatRegistry couples Track B Git sync to Track A ParseWorker and alters uploaded-doc behavior.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A3",
      milestone: "M9",
      area: "Persistence / Contracts",
      statement:
        "software_knowledge.api_contracts stores commit_sha (nullable) and uses UNIQUE NULLS NOT DISTINCT (repository_id, relative_path).",
      rationale:
        "commit_sha is needed for repo/path@commit citations of contract chunks; NULLS NOT DISTINCT keeps the path unique for future non-repository (uploaded) contracts where repository_id is NULL.",
      alternatives: "Derive commit from code_units; plain UNIQUE",
      chosenImpact: "Requires PostgreSQL 15+ (already the baseline).",
      alternativeImpact:
        "Plain UNIQUE treats NULL repository_id rows as distinct, allowing duplicate non-repo contract paths, while deriving commit from code_units adds fragile joins.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A4",
      milestone: "M9",
      area: "Security / Ref resolution",
      statement:
        "The contract snapshot bundle contains only contract-candidate files (.proto, .yaml, .yml, .json) of live code units at their committed snapshot overlaid with files changed by the current sync. Symlink entries are skipped by the M8 Git connector and still rejected by ImmutableSnapshotRefResolver.",
      rationale:
        "$ref/import targets resolve exclusively from this in-memory map; no filesystem or network access happens during parsing.",
      alternatives: "Read referenced files from the Git workspace",
      chosenImpact: "References to non-spec file types (e.g. .txt) resolve as not found (Malformed).",
      alternativeImpact:
        "Reading directly from the workspace filesystem opens SSRF/arbitrary-file-read vectors via malicious $ref or symlink traversal.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A5",
      milestone: "M9",
      area: "Security / Effective auth",
      statement:
        "Missing security at both operation and root level is persisted as {\"kind\":\"unknown\"} and never treated as anonymous; only explicit security: [] or {} alternative expresses anonymous access. Protobuf RPC methods and AsyncAPI MessageSchema entries are always Unknown.",
      rationale: "Avoids over-reporting endpoints as public. Protobuf has no standard auth declaration.",
      alternatives: "Default missing security to anonymous",
      chosenImpact: "Router/answer layer must render Unknown as \"not declared in the contract\".",
      alternativeImpact:
        "Defaulting missing security blocks to anonymous falsely advises engineers that unannotated internal endpoints are unauthenticated.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A6",
      milestone: "M9",
      area: "AsyncAPI / Auth & direction",
      statement:
        "AsyncAPI 2.x subscribe maps to direction send and publish to receive (application perspective, aligned with 3.x action). Server-level security applies to operations only when every declared server has security (OR-union); otherwise Unknown. 3.x security entries form OR alternatives with scheme scopes.",
      rationale:
        "AsyncAPI 2.x has no operation-level security; mixed secured/unsecured servers cannot be attributed safely.",
      alternatives: "Map 2.x verbs literally; use the first server's security",
      chosenImpact: "Conservative Unknown for mixed-server documents.",
      alternativeImpact:
        "Literal 2.x verb mapping reverses publisher/consumer direction relative to 3.x, and picking the first server misattributes mixed-security channels.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A7",
      milestone: "M9",
      area: "Limits / Contract parsing",
      statement:
        "Hemou:CodeKnowledge:Contracts caps (MaxSchemaDepth 32, MaxSpecFileBytes 1 MiB, MaxReferencedFiles 64, MaxTotalReferencedBytes 8 MiB, MaxExpandedNodes 200000, ParseTimeoutSeconds 10) enforced per parse; deep rendered schemas get x-hemou-truncated-ref and circular refs get x-hemou-circular-ref.",
      rationale:
        "Bounds CPU/memory against ref/alias bombs without rejecting legitimately deep but finite schemas in chunk rendering.",
      alternatives: "Fail on any deep schema",
      chosenImpact: "Over-limit or malformed specs leave the previous valid contract untouched.",
      alternativeImpact:
        "Failing on any deep rendered operation schema rejects valid enterprise OpenAPI specs, while omitting caps exposes the parser to billion-laughs YAML expansion bombs.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A8",
      milestone: "M9",
      area: "Integration events",
      statement:
        "ApiContractIndexedV1 carries RelativePath and CommitSha once at contract level; ApiOperationPayloadV1 items do not repeat them.",
      rationale: "Every operation of an event shares the same file and commit; avoids payload duplication.",
      alternatives: "Repeat path/commit per operation",
      chosenImpact: "Retrieval consumer combines contract-level path/commit with each operation when building chunks.",
      alternativeImpact:
        "Repeating path and commit SHA inside every operation payload inflates outbox JSONB size on large API specs.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A9",
      milestone: "M9",
      area: "Build / Package aliasing",
      statement: "protobuf-net.Reflection is referenced with Aliases=\"ProtobufNetReflection\" and consumed via extern alias.",
      rationale:
        "Google.Protobuf (transitive via Microsoft.ML.Tokenizers) defines the same Google.Protobuf.Reflection type names, causing ambiguous references.",
      alternatives: "Remove the transitive dependency",
      chosenImpact: "Only the two protobuf contract files use the alias.",
      alternativeImpact:
        "Removing transitive Microsoft.ML.Tokenizers breaks tokenizer support elsewhere; extern alias cleanly isolates the symbol collision.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A10",
      milestone: "M9",
      area: "Retrieval / api_specs profile",
      statement:
        "Migration 0017 adds retrieval.chunks.api_locator and a partial HNSW index for index_profile = 'api_specs' (768 dimensions); api_specs IndexProfile config (nomic-embed-text, 768, simple, 300/512/0) and ApiContractsOutboxConsumer (retrieval-api-contracts) delivered in C3.",
      rationale:
        "Keeps contract indexing schema clean; existing FTS index is not per-profile so no extra FTS index is needed.",
      alternatives: "Add the profile config in an earlier commit without consumer wiring",
      chosenImpact: "Delivered cleanly in C3 with nomic-embed-text 768-d profile and consumer.",
      alternativeImpact:
        "Registering an active profile without its outbox consumer creates unpopulated profile searches.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A11",
      milestone: "M9",
      area: "Retrieval / ACL guard",
      statement:
        "Migration 0017 creates retrieval.api_contract_acls (api_contract_id, acl_version, allowed_principals) enforcing strict monotonic version checks on Indexed and AclChanged events; stale Indexed events still rebuild chunk content using the newest stored principals.",
      rationale:
        "Retrieval must not read software_knowledge.*, so the monotonic guard needs its own retrieval-owned state; retrieval.chunks cannot store a version without a schema change per row.",
      alternatives: "Store acl_version on every chunk",
      chosenImpact: "One small guard table; no new migration file.",
      alternativeImpact:
        "Adding acl_version to every chunk row bloats retrieval.chunks and requires updating every chunk row on version bumps even when principals didn't downgrade.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A12",
      milestone: "M9",
      area: "Retrieval / ACL revocation",
      statement:
        "ApiContractAclChangedV1 with an empty principal set deletes the contract's api_specs chunks instead of updating them; non-empty sets only UPDATE allowed_principals (no re-embedding).",
      rationale: "retrieval.chunks.allowed_principals must be non-empty.",
      alternatives: "Keep chunks with a sentinel principal",
      chosenImpact: "Re-granting access requires the next Indexed event to restore chunks.",
      alternativeImpact:
        "Storing chunks with a fake sentinel principal still consumes vector/FTS index space and requires special-casing queries.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A13",
      milestone: "M9",
      area: "Retrieval / api_specs chunking",
      statement:
        "One chunk per operation/channel/RPC/message; text includes header, identifier, simple names of dotted identifiers (Names: line for simple FTS), contract, summary, effective auth JSON, request/response schema JSON, truncated deterministically to MaxTokens * 3.5 chars (overlap 0).",
      rationale: "The simple parser keeps /api/v1/orders/{id} and order.created intact but treats dotted proto names as one lexeme.",
      alternatives: "Use a custom text search configuration",
      chosenImpact: "Very large schemas are truncated in the chunk (full schema stays in the catalog).",
      alternativeImpact:
        "A custom Postgres FTS dictionary complicates migrations and hosted Postgres compatibility.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A14",
      milestone: "M9",
      area: "API / Contract catalog",
      statement:
        "GET /api/contracts and GET /api/contracts/{id} (Reader policy) filter by principal overlap in SQL on both contracts and operations; unauthorized or unknown ids return 404. Responses omit allowedPrincipals.",
      rationale: "Matches the M8 /api/code 404-not-403 convention.",
      alternatives: "Return 403",
      chosenImpact: "Hybrid search hits for api_specs chunks have an empty title until router/citation work (C4).",
      alternativeImpact:
        "Returning 403 discloses whether a given contract UUID exists in restricted repositories.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A15",
      milestone: "M9",
      area: "Retrieval / Routing plan",
      statement:
        "QueryRoutingPlan has (TargetProfiles, TypedFilters, Reason, UseStructuredQuery, StructuredPredicates); RoutingReason covers ManualOverride, StructuredMetadata, ApiIntent, EventIntent, RpcIntent, CodeIntent, DocsIntent, MixedIntent, LlmClassified, Fallback; DocsOnlyQueryRouter deleted.",
      rationale: "Preserves M3 structured routing inside the new plan with deterministic fixture assertions.",
      alternatives: "Keep predicates inside the handler",
      chosenImpact: "Callers read structured predicates from the plan.",
      alternativeImpact:
        "Leaving structured predicate parsing inside chat handlers fragments routing logic and breaks reusable multi-profile routing tests.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A16",
      milestone: "M9",
      area: "Retrieval / Router rules",
      statement:
        "RuleAndLlmQueryRouter is deterministic-first: (1) manual override wins, (2) M3 structured metadata -> docs, (3) signal rules for api_specs/code/docs, (4) intersect with permitted profiles; empty -> Fallback to all permitted profiles.",
      rationale: "Predictable, testable, zero added latency.",
      alternatives: "LLM-first routing",
      chosenImpact: "Ambiguous queries search all permitted profiles.",
      alternativeImpact:
        "LLM-first routing adds >2s CPU latency to every turn and introduces non-deterministic profile selection.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A17",
      milestone: "M9",
      area: "Retrieval / LLM classification",
      statement:
        "LLM classification is OFF by default (EnableLlmClassification=false). When enabled, runs only when no rule fires, bounded by LlmTimeoutSeconds, restricted to permitted profiles, and falls back deterministically on failure/timeout.",
      rationale: "Matches the M9 risk register (LLM routing must not add >2 s per turn on CPU).",
      alternatives: "Always classify with the LLM",
      chosenImpact: "No LLM call on the default path (asserted by tests).",
      alternativeImpact:
        "Invoking the LLM on every query slows down CPU chat turns and risks breaking deterministic routing SLAs.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A18",
      milestone: "M9",
      area: "Retrieval / Cross-profile fusion",
      statement:
        "Each target profile embeds and searches in parallel bounded by MaxConcurrentBranches (SemaphoreSlim), capped per branch at min(CandidateLimit, PerProfileCandidateLimit), and fused by rank-only RRF (sum 1/(60+rank)) with deterministic tie-breaks and IndexProfile provenance.",
      rationale: "Different embedding models produce incomparable similarity scales.",
      alternatives: "Score normalization across models",
      chosenImpact: "Single-profile plans keep the exact pre-M9 flow, with no per-profile cap.",
      alternativeImpact:
        "Raw cosine scores across qwen3-embedding (1024-d) and nomic-embed-text (768-d) have incompatible distributions, skewing fusion toward one profile.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A19",
      milestone: "M9",
      area: "Retrieval / Reranking & degraded branches",
      statement:
        "Cross-encoder reranker runs within each branch (never across fused multi-profile candidates). If one branch fails, it is skipped and remaining branches fuse; search fails only if all branches fail.",
      rationale:
        "Rerank logits from a mixed candidate set would reintroduce cross-model score comparison into fusion. A single unavailable profile should not break Auto chat.",
      alternatives: "Rerank the fused list; fail the whole search",
      chosenImpact: "Answers may omit one profile during partial outages (warning logged).",
      alternativeImpact:
        "Failing the entire Auto search when one embedding model is down degrades availability unnecessarily.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A20",
      milestone: "M9",
      area: "Conversation / Scopes & citations",
      statement:
        "ChatRequest.scopes (auto/docs/code/api_specs; unknown -> 400) overrides legacy mode; null/empty scopes + null mode uses Auto routing. Citations carry indexProfile and api block in existing locator JSONB (no migration).",
      rationale: "Frozen M9 frontend contract.",
      alternatives: "New citation columns",
      chosenImpact: "Old conversations keep rendering.",
      alternativeImpact:
        "Adding separate SQL columns requires backfilling legacy citations and creates nullable schema clutter.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A21",
      milestone: "M9",
      area: "Performance / Hardware scope",
      statement:
        "M9 router benchmark measured 386.6 ms p95 for 3-profile Auto-fallback over 9k chunks using fake query embeddings (147 MB test working set); Coordinator accepted 4.8 GB CPU scope referencing M7 3.52 s warm TTFT and deferring whole-stack 500-user load testing to M11 JMeter.",
      rationale: "Avoid overstating benchmark coverage while not blocking M9 on whole-stack load testing that M11 owns.",
      alternatives: "Claiming the 4.8 GB / TTFT targets from the router benchmark alone",
      chosenImpact: "M11 must report whole-stack RAM and TTFT under load.",
      alternativeImpact:
        "Misrepresenting synthetic fake-embedding router benchmarks as full-stack Ollama load proofs compromises engineering honesty.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A22",
      milestone: "M9",
      area: "Retrieval / API contract deletion tombstone",
      statement:
        "ApiContractRemovedV1 carries AclVersion; consumer deletes chunks and upserts is_deleted = true, acl_version = GREATEST(stored, event) without deleting the guard row. Stale Indexed retries (AclVersion <= stored) are skipped; re-added files receive a new ApiContractId.",
      rationale: "Out-of-order outbox delivery (a retried v1 index after revoke+remove) must not resurrect revoked content.",
      alternatives: "Deleting the guard row (allowed resurrection)",
      chosenImpact: "Tombstone rows remain for removed contracts (one small row each).",
      alternativeImpact:
        "Deleting the guard row allows a retried ApiContractIndexedV1 outbox message to recreate deleted/revoked chunks.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M9-A23",
      milestone: "M9",
      area: "Software knowledge / Parser resource bounds",
      statement:
        "YAML pre-scanned via YamlAliasExpansionGuard (saturating node counter at MaxExpandedNodes + 1, rejecting recursive/undefined aliases); api_specs chunks trimmed via canonical ITextTokenCounter binary-search prefix trim to MaxTokens=512.",
      rationale:
        "AC-M9-1 requires explicit, testable resource limits, and chunk budgets must use the same counter as the rest of retrieval.",
      alternatives: "Relying on the await-level timeout only; chars x 3.5 cap (allowed 538 tokens)",
      chosenImpact: "Oversized operations are truncated deterministically.",
      alternativeImpact:
        "Timeout-only protection lets YAML billion-laughs OOM the process before timeout fires, and naive char-ratio trimming overshoots the 512-token cap.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },

    // =========================================================================
    // Milestone M10 (M10-A1 .. M10-A16) — 16 items
    // =========================================================================
    {
      id: "M10-A1",
      milestone: "M10",
      area: "Persistence / Graph engine",
      statement:
        "The service graph is stored in plain PostgreSQL tables (software_knowledge.service_nodes, node_assertions, graph_edges, graph_slices; migrations 0018/0019) and traversed with a Dapper WITH RECURSIVE query in PostgresServiceGraphReadService. No extension is installed.",
      rationale:
        "Apache AGE is missing on several managed PostgreSQL offerings, and the per-hop ACL predicates are ordinary relational joins (ADR 0014).",
      alternatives: "Apache AGE (openCypher); Neo4j",
      chosenImpact: "Single standard Postgres image; traversal performance relies on the edge indexes and caps.",
      alternativeImpact:
        "Apache AGE limits managed Postgres portability and lacks GIN array-overlap ACL indexing; Neo4j adds a second database with duplicate ACL sync and licensing overhead.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A2",
      milestone: "M10",
      area: "Domain / Aggregate naming",
      statement:
        "Spec's ServiceNode aggregate/IServiceNodeRepository/ProvenanceKind are implemented as RepositoryGraphSlice write aggregate, canonical service_nodes identity rows, IServiceGraphRepository/DapperServiceGraphRepository, and GraphProvenance; read queries live on IServiceGraphReadService.",
      rationale:
        "The repository is the real ownership and consistency boundary (per-repo replace, ACL version, tombstone). A shared node root would make every sync contend on popular nodes, and set-based delete/insert is simpler in Dapper.",
      alternatives: "EF repository with a ServiceNode root",
      chosenImpact: "Names differ from the spec; behaviour matches the acceptance criteria.",
      alternativeImpact:
        "An EF ServiceNode root causes cross-repository write contention on shared nodes and slows bulk slice replacements.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A3",
      milestone: "M10",
      area: "Domain / Canonical identity",
      statement:
        "Nodes merge only on identical canonical keys (service, endpoint:http, endpoint:grpc, channel, event, schema, datastore, unresolved) or configured ServiceAliases; route params/GUIDs/numerics normalize to {}; keys capped at 512 chars.",
      rationale: "Fuzzy name matching would merge unrelated services and could link across ACL boundaries.",
      alternatives: "Similarity-based merging",
      chosenImpact: "Services named differently across repositories need an explicit alias.",
      alternativeImpact:
        "Fuzzy merging creates false dependency edges across unrelated services and can bridge restricted ACL boundaries.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A4",
      milestone: "M10",
      area: "Domain / Provenance & confidence",
      statement:
        "Every assertion and edge carries declared, inferred, or unresolved provenance and confidence in [0, 1]; within a slice, deduplication keeps highest provenance/confidence and drops self-loops.",
      rationale: "Lets the UI and answers distinguish contract facts from heuristics.",
      alternatives: "Boolean \"verified\" flag",
      chosenImpact: "Inferred-only nodes are shown with lower-confidence badges.",
      alternativeImpact:
        "A boolean verified flag collapses heuristic client calls and unresolvable targets together, misleading engineers during impact analysis.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A5",
      milestone: "M10",
      area: "Concurrency / Slice rebuild",
      statement:
        "RebuildRepositoryGraphSliceCommand rebuilds the entire repository slice under pg_advisory_xact_lock(hashtextextended('graph-slice:' || repoId, 0)), enforces monotonic acl_version (SkippedStale), and uses durable tombstones on removal.",
      rationale: "Matches the M8/M9 monotonic ACL-version and tombstone semantics; full rebuilds avoid incremental diff bugs.",
      alternatives: "Incremental edge diffs",
      chosenImpact: "Rebuild cost is linear in repository size.",
      alternativeImpact:
        "Incremental graph diffs risk orphaned edges and miss out-of-order ACL version protection.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A6",
      milestone: "M10",
      area: "Persistence / Orphan nodes",
      statement:
        "Canonical service_nodes rows whose last assertion was removed are not garbage-collected; they stay invisible (no authorized assertion) and are reused if the key reappears.",
      rationale: "Avoids cross-repository delete races on shared identities.",
      alternatives: "Delete nodes when the last assertion goes",
      chosenImpact: "Orphan rows accumulate until a future cleanup job.",
      alternativeImpact:
        "Deleting canonical service_nodes inline races with concurrent repository syncs inserting assertions for the same canonical key.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A7",
      milestone: "M10",
      area: "Security / Per-hop ACL",
      statement:
        "Every recursive CTE step checks edge allowed_principals, owning repository live ACL, and an authorized assertion on the target node; unauthorized intermediate nodes stop the walk and hidden nodes return 404.",
      rationale: "Zero-leak requirement (AC-M10-3): no existence leak through paths, counts or truncation flags.",
      alternatives: "Filtering the final result set only",
      chosenImpact: "Users with partial access see a smaller graph, not a redacted one.",
      alternativeImpact:
        "Post-filtering final traversal outputs leaks restricted intermediate services through transitive reachability and truncation metadata.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A8",
      milestone: "M10",
      area: "Limits / Traversal bounds",
      statement:
        "MaxTraversalDepth 4 (validator <= 8), MaxExpandedNodes 200, MaxExpandedEdges 500, and QueryTimeoutSeconds 2 enforced in read service; depth is clamped (depth <= 0 -> 400); cycles stopped via path array; hits return truncated=true + truncationReason.",
      rationale: "Bounded work per request on CPU-only hardware.",
      alternatives: "Unbounded traversal; rejecting large depths",
      chosenImpact: "Large neighborhoods are partial and say so.",
      alternativeImpact:
        "Unbounded recursive CTEs risk CPU exhaustion or infinite cycles on dense service graphs.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A9",
      milestone: "M10",
      area: "Configuration / GraphRAG caps",
      statement:
        "Server caps live solely in Hemou:CodeKnowledge:Graph and are enforced by IServiceGraphReadService; Hemou:Retrieval:GraphRag holds only Enabled, DefaultMaxDepth, MaxSeeds, and MaxExpandedChunks.",
      rationale: "Two sets of caps could disagree, and GraphRAG cannot bypass the read service.",
      alternatives: "Duplicate caps per consumer",
      chosenImpact: "One place to tune traversal limits.",
      alternativeImpact:
        "Duplicate caps under Retrieval:GraphRag create drift and risk letting GraphRAG exceed server-enforced graph limits.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A10",
      milestone: "M10",
      area: "Integration events",
      statement: "No ServiceGraphUpdated event is introduced.",
      rationale: "Retrieval reads the graph live through IServiceGraphReadService and keeps no projection, so the event would have no consumer.",
      alternatives: "Publish an unused event",
      chosenImpact: "Add the event when a projection or cache needs invalidation.",
      alternativeImpact:
        "Publishing an unconsumed integration event adds outbox traffic and dead-letter noise with zero subscribers.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A11",
      milestone: "M10",
      area: "Retrieval / GraphRAG seeds",
      statement:
        "Router adds RoutingReason.ImpactIntent targeting code + api_specs; GraphRagExpander extracts up to MaxSeeds terms and expands only when exactly one authorized node matches exactly (ambiguous/unknown seeds fall back to plain hybrid search).",
      rationale: "Guessing between several candidate nodes would produce confident but wrong blast radii.",
      alternatives: "Expanding every candidate",
      chosenImpact: "Ambiguous questions get ordinary hybrid answers.",
      alternativeImpact:
        "Expanding every ambiguous seed floods the 4096-token prompt with unrelated service neighborhoods and confuses the answer.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A12",
      milestone: "M10",
      area: "Retrieval / Fusion & budget",
      statement:
        "Up to MaxExpandedChunks authorized edges become commit-pinned code-locator hits fused as one additional list in rank-only RRF (k=60) within the 4096-token budget, counting toward abstention evidence.",
      rationale: "Graph hits have no comparable similarity score (ADR 0013 rank-only fusion).",
      alternatives: "Score normalization; a separate graph prompt section",
      chosenImpact: "Graph evidence competes with hybrid hits for context space.",
      alternativeImpact:
        "Arbitrary synthetic scores bias RRF unpredictably, and an unbounded separate graph prompt section blows past the 4096-token num_ctx window.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A13",
      milestone: "M10",
      area: "Conversation / Framing",
      statement:
        "Impact answers frame results as \"potentially affected services within the indexed snapshot visible to you\"; system prompt has static text only while seed/summary enter nonce-delimited service_graph_impact untrusted block; CompositeCitationAclVerifier re-verifies edge citations on reload.",
      rationale: "Static extraction misses dynamic, unindexed and hidden callers. Repository text must stay outside trusted instructions.",
      alternatives: "\"Services that will break\"; seed names in the system prompt",
      chosenImpact: "Users are told the answer is bounded by indexing and their access.",
      alternativeImpact:
        "Putting repo-controlled node names in the system prompt enables indirect prompt injection, and claiming guaranteed breakage misrepresents static analysis.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A14",
      milestone: "M10",
      area: "API / Edge evidence staleness",
      statement:
        "GET /api/graph/edges/{id}/evidence reads the snippet from the immutable code snapshot at the edge's own commit with caller principals; missing snapshots return stale = true and no snippet.",
      rationale: "Citations must be commit-pinned (M8 convention).",
      alternatives: "Fall back to the latest commit",
      chosenImpact: "The UI shows a stale badge until the repository re-syncs.",
      alternativeImpact:
        "Serving latest-commit code for an older-commit edge locator causes line-number drift and shows misleading evidence snippets.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A15",
      milestone: "M10",
      area: "Known issue (M9)",
      statement:
        "SharpYaml rejects the flow scalar [orders:write] in samples/repos/order-service/contracts/order-api.yaml line 24, so that file is skipped by M9 contract indexing and M10 graph extraction; client calls still yield inferred endpoint assertions.",
      rationale: "Pre-existing M9 parser behaviour; fixing it is outside M10 scope.",
      alternatives: "Quote the scope in the sample; relax the guard",
      chosenImpact: "Order-service endpoint nodes show inferred provenance in the demo.",
      alternativeImpact:
        "Relaxing YamlAliasExpansionGuard weakens YAML bomb protection; modifying M9 samples mid-M10 mixes milestone scopes.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M10-A16",
      milestone: "M10",
      area: "Evaluation / US-7 cases",
      statement:
        "eval/golden-dataset.json and eval/fixtures/frozen-embeddings.json move to 1.2.0 with q-071..q-076 US-7 cases and 3 contract chunks on frozen dims 12-14 while keeping the eval runner schema unchanged.",
      rationale: "Keeps the eval schema stable; smoke mode uses frozen embeddings, not live graph traversal.",
      alternatives: "Extending the runner with graph expectation fields",
      chosenImpact: "Live evaluation still measures citation quality for US-7 questions.",
      alternativeImpact:
        "Changing the eval schema forces breaking updates across CI evaluation harnesses when dedicated graph integration tests already verify blast-radius sets.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },

    // =========================================================================
    // Milestone M11 (M11-A1 .. M11-A15) — 15 items
    // =========================================================================
    {
      id: "M11-A1",
      milestone: "M11",
      area: "Deployment / Topology",
      statement:
        "v1.0.0 targets one VM running Docker Compose: the same digest-pinned images run locally and in production, with Caddy terminating TLS 1.2/1.3 and adding HSTS (ADR 0015).",
      rationale: "Matches the PRD's single-tenant on-premises scope and keeps local/prod parity testable.",
      alternatives: "Kubernetes/Helm; Nginx TLS termination",
      chosenImpact: "Horizontal scaling and multi-instance state are out of scope for v1.0.0.",
      alternativeImpact:
        "Kubernetes/Helm adds cluster operational complexity outside v1.0.0's single-VM scope; Nginx lacks Caddy's built-in ACME simplicity.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A2",
      milestone: "M11",
      area: "Observability / Licensing",
      statement:
        "The bundled stack is OTel Collector, Prometheus, Alertmanager, Pushgateway and Aspire Dashboard. Grafana (AGPL) is not bundled; operators may attach their own.",
      rationale: "Strictly permissive licences across every image.",
      alternatives: "Grafana/Loki/Tempo",
      chosenImpact: "Dashboards are Aspire/Prometheus UIs; alerting is rule-based.",
      alternativeImpact:
        "Bundling Grafana/Loki/Tempo introduces AGPL-3.0 images into the repository's distribution manifest.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A3",
      milestone: "M11",
      area: "Load testing / Tooling",
      statement:
        "Load tests use Apache JMeter (Apache-2.0) run from a container. NBomber (commercial licence) and bundled k6 (AGPL) are excluded.",
      rationale: "Permissive-only rule.",
      alternatives: "NBomber, k6",
      chosenImpact: "Plans are .jmx; results are documented in docs/capacity-and-sizing.md.",
      alternativeImpact:
        "NBomber requires a commercial license and bundling k6 violates the zero-AGPL policy.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A4",
      milestone: "M11",
      area: "Load testing / Scope honesty",
      statement:
        "The benchmark VM had 1 vCPU and 4.8 GB. The 100-thread mixed run was the local ceiling; the 500-user scenario, CPU TTFT (M7 measured 3.52 s) and >= 50 pages/min ingestion were not verified locally. Production sizing figures are estimates and labelled as such.",
      rationale: "Never report results that were not executed.",
      alternatives: "Extrapolated claims",
      chosenImpact: "A production-hardware run is required before claiming the 500-user SLOs.",
      alternativeImpact:
        "Publishing extrapolated 500-user SLO claims without executing them misleads production operators on capacity.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A5",
      milestone: "M11",
      area: "Load testing / Benchmark overrides",
      statement:
        "The benchmark lifted Hemou:Security:RateLimit:* to 10,000/min; with defaults, 94% of search requests correctly returned 429.",
      rationale: "Measures service capacity rather than the per-user limiter.",
      alternatives: "Many distinct test users",
      chosenImpact: "Production keeps the default limits.",
      alternativeImpact:
        "Creating hundreds of synthetic OIDC test users complicates JMeter setup without changing server-capacity measurements.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A6",
      milestone: "M11",
      area: "Local OIDC",
      statement:
        "Local Compose serves Keycloak over HTTP; the startup validator accepts HTTP metadata only when Mode=Local and Hemou:Deployment:AllowInsecureOidcMetadataInLocalMode=true. Production always requires HTTPS metadata.",
      rationale: "Local demo must run without a private CA while production stays fail-fast.",
      alternatives: "Self-signed Keycloak TLS locally",
      chosenImpact: "The opt-in is explicit and audited by the validator.",
      alternativeImpact:
        "Self-signed TLS inside local Compose forces developers to import private root CAs into .NET, Chromium, and containers on every workstation.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A7",
      milestone: "M11",
      area: "Privacy / DSR deletion",
      statement:
        "Delete removes conversations, feedback and non-evidential workflow data or pseudonymizes the actor where records must be retained, redacts PII-tagged derived metadata and the search projection atomically, retains original blobs per policy, and tombstones audit payloads (AuditPayloadTombstoned) so VerifyAuditChain stays valid. Requests are self-only or audited Admin.",
      rationale: "GDPR Art. 17 balanced against evidential retention and hash-chain integrity.",
      alternatives: "Hard-deleting audit rows (breaks chain)",
      chosenImpact: "Retained evidence is pseudonymized, not erased.",
      alternativeImpact:
        "Hard-deleting rows from audit.audit_entries breaks sequence contiguity and invalidates prev_hash/entry_hash verification across all subsequent entries.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A8",
      milestone: "M11",
      area: "Evaluation / Container runs",
      statement:
        "The API image does not contain eval/ or samples/; in-container evaluation requires mounting both read-only.",
      rationale: "The demo corpus and golden dataset do not belong in a production image.",
      alternatives: "Copying them into the image",
      chosenImpact: "CI eval-smoke and local runs are unaffected.",
      alternativeImpact:
        "Baking samples/ and eval/ into the production API image bloats image size and ships demo fixtures into production.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A9",
      milestone: "M11",
      area: "Operations / Health latency",
      statement:
        "When Ollama is slow, /health latency approaches the AI health timeout (observed ~5 s under load).",
      rationale: "The AI provider check is synchronous.",
      alternatives: "Cached health checks",
      chosenImpact: "Load balancer probes should use generous timeouts or liveness-only endpoints.",
      alternativeImpact:
        "Caching health status can mask sudden PostgreSQL or provider outages until the cache TTL expires.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A10",
      milestone: "M11",
      area: "Scaling / Deferred",
      statement:
        "The approval SSE replay buffer (M5-A6) and the tool rate limiter (LA-14) remain in-memory and single-instance.",
      rationale: "Consistent with the single-VM topology.",
      alternatives: "Redis/Postgres-backed state",
      chosenImpact: "Must be externalized before running more than one API instance.",
      alternativeImpact:
        "Adding Redis for single-VM v1.0.0 consumes scarce RAM on the 4.8 GB target with zero multi-instance benefit.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A11",
      milestone: "M11",
      area: "DR / Recovery objectives",
      statement:
        "Local backup/restore and chaos recovery were measured (API 9-11 s, PostgreSQL 14 s, Caddy 19 s). Host-loss RTO of 2 h and production PITR are documented targets still to be drilled on real infrastructure.",
      rationale: "Local Docker cannot simulate host loss.",
      alternatives: "Simulate full cloud VM host-loss and managed PITR in local Docker Compose",
      chosenImpact: "Recorded in docs/runbooks/dr-drill.md §4.",
      alternativeImpact:
        "Local Docker containers cannot faithfully exercise cloud VM provisioning or managed Postgres PITR restore paths.",
      source: "docs/assumptions-and-decisions.md",
      inferred: true
    },
    {
      id: "M11-A12",
      milestone: "M11",
      area: "Privacy / Principal forms",
      statement:
        "DSR matching covers both the raw subject and the canonical user:<sub> principal (DataSubjectPrincipals.ForSubject). Removing a sole ACL grant leaves a dsr-erased: deny-all pseudonym, because allowed_principals must be non-empty.",
      rationale: "Persisted ACLs, workflows and audit entries use the canonical form.",
      alternatives: "Normalizing stored principals by migration",
      chosenImpact: "Documents only the subject could see stay inaccessible to everyone.",
      alternativeImpact:
        "Migrating historical immutable audit payloads and legacy ACL rows risks breaking existing digests or leaving empty allowed_principals arrays.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A13",
      milestone: "M11",
      area: "Privacy / Accountability record",
      statement:
        "The erasure request's own audit trail (resource_id = dsr:<id>) is kept after the tombstone; aliases are stripped and the payload follows normal payload retention. DSR request rows are purged hourly by DsrRetentionWorker after DsrRecordRetentionDays.",
      rationale: "GDPR Art. 5(2) accountability for the erasure itself.",
      alternatives: "Erasing the request record immediately",
      chosenImpact: "The request record is the only retained link to the subject.",
      alternativeImpact:
        "Immediately deleting the DSR accountability record leaves the organization unable to prove an erasure request was fulfilled.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A14",
      milestone: "M11",
      area: "Operations / Backup gate scope",
      statement:
        "The validator requires PreMigrationBackupRequired=true whenever RunMigrationsOnStartup=true outside Development, except Mode=Local, where disposable data makes the gate optional.",
      rationale: "Fail-fast for production without blocking local demos.",
      alternatives: "Enforcing in Local mode",
      chosenImpact: "Local operators may opt in.",
      alternativeImpact:
        "Enforcing backup markers in disposable Local mode blocks one-command developer demos.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M11-A15",
      milestone: "M11",
      area: "Load testing / Search label",
      statement:
        "search.jmx measures document-catalog search (GET /api/documents, ILIKE over metadata), not hybrid retrieval; hybrid-retrieval latency comes from the M7 100k-chunk benchmark (p95 108 ms c1 / 520 ms c4).",
      rationale: "Prevents overstating what the JMeter run measured.",
      alternatives: "Re-running JMeter against chat retrieval on 1 vCPU",
      chosenImpact: "A production-hardware hybrid run is still recommended.",
      alternativeImpact:
        "Running full hybrid retrieval + Ollama load in JMeter on 1 vCPU saturates CPU on LLM/embedding inference rather than measuring HTTP search throughput.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },

    // =========================================================================
    // Milestone M12 (M12-A1 .. M12-A3) — 3 items
    // =========================================================================
    {
      id: "M12-A1",
      milestone: "M12",
      area: "Data classification (D1)",
      statement:
        "admin_sources adds data_classification (Public, Internal, Confidential, Restricted, default Internal) and allow_external_ai_egress (default false); documents inherit source classification with no per-document override.",
      rationale: "Domain previously had no classification concept; source-level policy prevents accidental egress.",
      alternatives: "Per-document classification",
      chosenImpact: "External egress is allowed only when opted-in AND Public/Internal.",
      alternativeImpact:
        "Per-document classification overrides complicate ingestion inheritance, UI workflows, and ACL/policy auditing in v1.1.0.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M12-A2",
      milestone: "M12",
      area: "Secret references (D2)",
      statement:
        "ISecretResolver resolves env:NAME and file:NAME references only; encrypted-at-rest DB secrets via DataProtection are deferred; ProductionConfigStartupValidator warns if legacy Hemou:Ai:ApiKey is set outside Development.",
      rationale: "Zero plaintext keys in DB, logs, traces, errors, or outbox without introducing key-ring complexity.",
      alternatives: "DataProtection encrypted DB secrets",
      chosenImpact: "Operators supply secrets via environment variables or mounted secret files.",
      alternativeImpact:
        "Storing DataProtection-encrypted keys in PostgreSQL requires persistent key-ring management and adds write-only secret rotation risk.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },
    {
      id: "M12-A3",
      milestone: "M12",
      area: "Denied egress & scope (D3, D4)",
      statement:
        "Denied egress falls back to local Ollama/Tesseract when configured, or fails closed (external_egress_denied); embeddings never fall back across differing dimensions; M12 routes ingestion stages only (chat/RAG unchanged).",
      rationale: "Preserves vector-space integrity and keeps chat behavior untouched.",
      alternatives: "Cross-dimension fallback",
      chosenImpact: "Binding-time and runtime dimension guards reject mismatched providers.",
      alternativeImpact:
        "Falling back across differing embedding dimensions corrupts pgvector HNSW/cosine indexes and silently breaks search recall.",
      source: "docs/assumptions-and-decisions.md",
      inferred: false
    },

    // =========================================================================
    // Process / Delivery Assumptions (P-01 .. P-14 from docs/plans/assumptions-register.md)
    // =========================================================================
    {
      id: "P-01",
      milestone: "Process",
      area: "Git & Safety",
      statement:
        "Start M1 from master (e60c33e, identical to origin/develop) and stack each milestone on a dedicated branch feature/m<n>-<slug> without pushing to origin or mutating the user's primary checkout (D:\\Work\\repos\\enterprise-ai-assistant\\hemou).",
      rationale:
        "User's primary checkout is on local develop (00c4601) with uncommitted .env.example and web/package-lock.json; PRD rule 7 forbids unapproved pushes and user plans to review all deliverables personally.",
      alternatives: "Work directly on the primary checkout or push feature branches automatically to origin",
      chosenImpact: "Low risk; fully reversible. User can review every branch/commit before merging/pushing.",
      alternativeImpact:
        "Mutating the primary checkout risks losing uncommitted local edits, and auto-pushing violates user review constraints.",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },
    {
      id: "P-02",
      milestone: "Process",
      area: "Orchestration",
      statement:
        "Create one fresh Opus 5.5 lead session per milestone (sequentially), each spawning a Gemini 4 Hydrogen coding subsession for implementation commits.",
      rationale:
        "Each milestone spans 25-55 files and 5-11 commits; isolating one Opus lead per milestone prevents context saturation while strictly enforcing Opus steering + Hydrogen coding + Neon auditing.",
      alternatives: "Reuse a single long-lived Lead session across all milestones M1-M11",
      chosenImpact: "Higher reliability & cleaner commit history per milestone.",
      alternativeImpact:
        "Long-lived sessions saturate context windows across 11 milestones, degrading architectural review rigor and increasing error rates.",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },
    {
      id: "P-03",
      milestone: "Process",
      area: "Hardware & Testing",
      statement:
        "Automated tests use Testcontainers (PostgreSQL 17 + pgvector) and mocked/fake AI endpoints in fast suites, plus targeted smoke checks against local Ollama (llama3.2:3b, qwen3-embedding:0.6b) within the ~4.8 GB Docker RAM / CPU ceiling.",
      rationale:
        "Avoids OOM and multi-minute CPU LLM timeouts in CI/automated test loops while proving real integration where required.",
      alternatives: "Run live Ollama LLM inference inside every unit/integration test",
      chosenImpact: "High fidelity without flaking on CPU-only hardware.",
      alternativeImpact:
        "Live CPU LLM inference in every test suite causes OOM crashes and multi-minute timeouts within the 4.8 GB envelope.",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },
    {
      id: "P-04",
      milestone: "Process",
      area: "Licensing",
      statement:
        "Strictly permissive OSS only (MIT / Apache-2.0 / BSD / ISC) for all bundled libraries and containers (SeaweedFS, PdfPig, Markdig, pdfjs-dist, Prometheus + Alertmanager, Apache JMeter, MIT Mediator or in-house dispatcher, NetArchTest.Rules/ArchUnitNET).",
      rationale: "Avoids AGPLv3 (MinIO, Grafana, k6) and commercial licenses (MediatR v13+, NBomber).",
      alternatives: "Allow AGPLv3 containers (MinIO, Grafana, k6) and commercial NuGet packages (MediatR v13+, NBomber)",
      chosenImpact: "Safe for public portfolio and enterprise adoption.",
      alternativeImpact:
        "Bundling AGPLv3 or commercial-EULA dependencies creates adoption blockers for proprietary enterprise deployments.",
      source: "docs/plans/assumptions-register.md",
      inferred: false
    },
    {
      id: "P-05",
      milestone: "Process",
      area: "PRD Open Questions",
      statement:
        "Apply PRD §13 defaults: Q1 = Mock internal API only in v1; Q2 = Local folder + Git connectors first (SharePoint/OneDrive deferred); Q3 = Certificate expiry answered via structured queries (no proactive notifications in v1).",
      rationale: "Recorded in docs/PRD.md as defaults pending user confirmation; avoids speculative scope expansion.",
      alternatives: "Build live Jira/SAP/SharePoint connectors and email/Teams alert pipelines in v1",
      chosenImpact: "Easy to extend in post-v1.0 milestones.",
      alternativeImpact:
        "Speculative enterprise SaaS connectors explode scope, require external tenant credentials, and delay core platform hardening.",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },
    {
      id: "P-06",
      milestone: "Process",
      area: "Documentation",
      statement:
        "Record milestone-level implementation assumptions both in-repo (docs/assumptions-and-decisions.md) and in this session register with context and diagrams.",
      rationale: "Ensures assumptions are permanently versioned with deliverables for the user's independent review.",
      alternatives: "Keep architectural assumptions only in ephemeral chat transcripts",
      chosenImpact: "Zero runtime overhead; full auditability.",
      alternativeImpact:
        "Ephemeral assumptions disappear after session compaction, leaving future maintainers without rationale for deviations or trade-offs.",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },
    {
      id: "P-07",
      milestone: "Process",
      area: "Model Catalog",
      statement:
        "User requested Opus 5.6 for the credit & timing plan audit, but claude-opus-5.6 is not available in the runtime model catalog; used claude-opus-5.5 (latest available Opus).",
      rationale: "Only claude-opus-5.5 and claude-opus-4.8-fast exist in the Opus family in this environment.",
      alternatives: "Block execution until an unavailable model ID appears or silently downgrade to a non-Opus tier",
      chosenImpact: "Same Opus-tier analytical quality; noted transparently for user review.",
      alternativeImpact:
        "Blocking stalls delivery indefinitely, while silent substitution undermines transparent governance.",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },
    {
      id: "P-08",
      milestone: "Process",
      area: "Credit & Batching",
      statement:
        "Opus Lead reviews at 2-3 phase gates (3-5 commits per phase), capped at <=4 user turns and <=30 tool calls/milestone, delegating mechanical diff checks to an in-turn 1x code-review subagent and reading only risky diffs (Domain, migrations, authz, contracts).",
      rationale:
        "Observed telemetry showed Opus 15x user turns accounted for ~88% of projected premium (~1,770 / 2,015); phase batching cuts premium by ~54% while keeping Opus steering & review intact.",
      alternatives: "Have the 15x Opus Lead review every single commit in a separate turn",
      chosenImpact: "Larger review batch mitigated by Hydrogen self-verification gate, 1x pre-pass, and independent audit.",
      alternativeImpact:
        "Per-commit 15x Opus turns exhaust premium credit allowances prematurely (as seen in the M1 315-credit baseline).",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },
    {
      id: "P-09",
      milestone: "Process",
      area: "Single Test Anchor",
      statement:
        "Opus does not re-run builds/tests when fast-forwarding Hydrogen's verified HEAD SHA (re-runs only if Opus edits code or resolves a conflict); the Independent Auditor performs the single authoritative full-suite re-run on final HEAD.",
      rationale:
        "Eliminates triple Testcontainers PG17 + ng test runs on 4.8 GB CPU Docker (~10-20 min/milestone saved) while maintaining independent verification.",
      alternatives: "Re-run the entire Testcontainers + ng test suite independently in Hydrogen, Lead, and Auditor",
      chosenImpact: "SHA pinning prevents stale or fabricated test evidence.",
      alternativeImpact:
        "Triple full-suite runs waste 10-20 minutes per milestone and contend on local Docker memory.",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },
    {
      id: "P-10",
      milestone: "Process",
      area: "Tiered Audits",
      statement:
        "Every milestone is independently audited; Deep audit for high-risk milestones (M1, M4, M5, M7, M11) and Light audit (diff + AC trace + arch tests + full test suite once) for M2, M3, M6, M8, M9, M10, with automatic escalation to Deep on any red finding. Mechanical audit fixes route directly to Hydrogen.",
      rationale:
        "Focuses audit effort where security/architecture/ops risk is highest while keeping 100% test & AC verification on every milestone.",
      alternatives: "Skip audits on low-risk milestones or run full manual Deep audits on all 11 milestones",
      chosenImpact: "Reversible per milestone; zero skipped audits.",
      alternativeImpact:
        "Skipping audits lets subtle bugs slip into develop, whereas uniform Deep audits burn excess time/tokens on lower-risk milestones.",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },
    {
      id: "P-11",
      milestone: "Process",
      area: "Sequential Code + Pipelined Prep",
      statement:
        "Code milestones remain strictly sequential; only non-code/no-Docker M(n+1) Prep Digests run in parallel during M(n) audit.",
      rationale:
        "Milestone specs form a strict dependency chain and 4.8 GB CPU Docker cannot safely run parallel Testcontainers/Ollama stacks; prep digests save ~8-15 Opus kickoff calls.",
      alternatives: "Run multiple code milestones simultaneously with parallel Docker/Testcontainers stacks",
      chosenImpact: "Zero rebase/OOM risk; faster handoffs.",
      alternativeImpact:
        "Concurrent Docker/Testcontainers stacks blow past the 4.8 GB RAM ceiling and cause complex cross-milestone rebases.",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },
    {
      id: "P-12",
      milestone: "Process",
      area: "Quota Guard & 402 Protocol",
      statement:
        "Coordinator uses event-driven notify_on_idle (never pings Opus for status), logs actual premium from assistant_usage_events after each milestone, pauses before starting M(n+1) if projected spend exceeds 85% of remaining allowance, and applies a clean wip: commit + handoff protocol on HTTP 402.",
      rationale: "Prevents mid-milestone quota stalls like the Nov 30 HTTP 402 event.",
      alternatives: "Poll Opus sessions repeatedly for progress and start milestones without budget checks",
      chosenImpact: "Fully reversible; gives user clear checkpoint control.",
      alternativeImpact:
        "Status polling wastes premium turns and mid-milestone HTTP 402 stalls leave dirty, uncheckpointed worktrees.",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },
    {
      id: "P-13",
      milestone: "Process",
      area: "Billing Formula & Option B",
      statement:
        "Credit projections assume Copilot billing = user turn x model multiplier (in-turn subagent calls at their own multiplier). Option A (visible Hydrogen subsession, ~930 premium) is active; Option B (Hydrogen as in-turn sync subagent, ~620 premium) is deferred as an optional pilot pending user approval.",
      rationale:
        "Local SQLite records request_multiplier (15x Opus, 1x Hydrogen/Neon/GPT) but not the account's exact monthly ceiling.",
      alternatives: "Switch immediately to Option B (in-turn subagent Hydrogen) without user sign-off",
      chosenImpact: "Verify actual billed count on GitHub billing dashboard after M2 and re-baseline if needed.",
      alternativeImpact:
        "Changing subagent visibility and billing topology without confirmation reduces user visibility into Hydrogen coding subsessions.",
      source: "docs/plans/assumptions-register.md",
      inferred: false
    },
    {
      id: "P-14",
      milestone: "Process",
      area: "Plan-Review Gate & Live Todos",
      statement:
        "Every milestone lead (Opus), coding worker (Hydrogen), and audit subsession launches in mode: \"plan\" (verifying & updating its plan against repo HEAD and initializing SQL todos + todo_deps first). Coordinator reviews & approves every Opus Lead and Auditor plan; Opus Lead reviews & approves Hydrogen's plan before coding.",
      rationale:
        "User-directed governance rules (\"let it verify the plan and update it first and all should make todoloist updated\" + \"you should review their updated plan before excusion\").",
      alternatives: "Launch Lead, Hydrogen, and Auditor directly in autopilot execution mode",
      chosenImpact:
        "Adds minimal cost (~0-1 Opus turn for Hydrogen plan sign-off; Coordinator plan approval transitions Opus directly from plan -> autopilot at 0 extra turns).",
      alternativeImpact:
        "Launching directly in autopilot risks stale assumptions against HEAD and skips structured dependency tracking.",
      source: "docs/plans/assumptions-register.md",
      inferred: true
    },

    // =========================================================================
    // Process / Delivery Assumptions (P-15 .. P-20 from coordinator session)
    // =========================================================================
    {
      id: "P-15",
      milestone: "Process",
      area: "Documentation Naming",
      statement:
        "Standardize milestone specs on 3-digit prefixes (M000-M011 in docs/milestones/) and ADRs on 4-digit prefixes (0001-0016 in docs/adr/) while preserving backwards-compatible internal narrative cross-references.",
      rationale:
        "Zero-padded numeric filenames sort lexicographically in file browsers and tooling across M0-M12.",
      alternatives: "Keep variable-width M1/M2/M10 filenames without zero-padding",
      chosenImpact: "Clean lexicographical ordering across all milestone and ADR indexes.",
      alternativeImpact:
        "Unpadded M1/M10 names sort M10 before M2 in directory listings and scripts.",
      source: "coordinator session (not in repo)",
      inferred: true
    },
    {
      id: "P-16",
      milestone: "Process",
      area: "ERD Maintenance",
      statement:
        "Assign docs/db/erd.md exclusively to a persistent Neon ERD maintainer session that syncs schema diagrams post-audit rather than editing the ERD inside milestone coding branches.",
      rationale:
        "Milestone branches frequently add migrations (0001-0021 through M12; 0001-0025 as of v1.1.2); centralizing ERD updates prevents repeated merge conflicts across branches.",
      alternatives: "Require every milestone coding branch to manually edit docs/db/erd.md",
      chosenImpact: "Zero ERD merge conflicts across M1-M12; ERD synced cleanly after milestone audit sign-off.",
      alternativeImpact:
        "Per-milestone ERD edits collide whenever prep or parallel tracks touch database tables.",
      source: "coordinator session (not in repo)",
      inferred: true
    },
    {
      id: "P-17",
      milestone: "Process",
      area: "Branching / Local Sync",
      statement:
        "Fast-forward and merge verified milestone branches locally into local develop after audit PASS without pushing to origin until final user inspection.",
      rationale:
        "Honors the local-only git safety boundary while letting each subsequent milestone branch stack cleanly on verified develop.",
      alternatives: "Keep all milestone branches disconnected or push intermediate branches to remote origin",
      chosenImpact: "Linear, auditable local develop history ready for single-step user push when approved.",
      alternativeImpact:
        "Disconnected branches force complex multi-branch rebases, while remote pushes violate user authorization rules.",
      source: "coordinator session (not in repo)",
      inferred: true
    },
    {
      id: "P-18",
      milestone: "Process",
      area: "Parallelism Strategy",
      statement:
        "Run Track A hardening (M7) in parallel with Track B software knowledge streams (M8-M10) once shared core contracts stabilize, reconciling at Lead merge gates.",
      rationale:
        "Track B (Git/code indexing, API contracts, service graph) is orthogonal to Track A parser isolation and resilience hardening, compressing wall-clock delivery.",
      alternatives: "Execute M7, M8, M9, and M10 strictly one-by-one in serial order",
      chosenImpact: "Faster delivery with Lead-reconciled merge gates (e.g., M7-A4 test reconciliation).",
      alternativeImpact:
        "Pure serial execution doubles calendar duration without reducing domain coupling since Track B lives in SoftwareKnowledge.",
      source: "coordinator session (not in repo)",
      inferred: true
    },
    {
      id: "P-19",
      milestone: "Process",
      area: "Execution Playbook",
      statement:
        "Apply Zero-Compromise Speedup Playbook v4: phase-gated Opus reviews, Hydrogen coding batches, single authoritative Auditor full-suite re-run, and pipelined non-code prep digests without relaxing build/test/security gates.",
      rationale:
        "Balances Copilot premium credit efficiency and 4.8 GB Docker CPU constraints against strict engineering rigor.",
      alternatives: "Either relax security/architecture audits or revert to unbatched per-commit 15x Opus turns",
      chosenImpact: "Maintains -warnaserror, NetArchTest, security suites, and independent audits at ~50%+ lower credit burn.",
      alternativeImpact:
        "Relaxing gates degrades code/security quality, while unbatched turns exhaust credit allowances prematurely.",
      source: "coordinator session (not in repo)",
      inferred: true
    },
    {
      id: "P-20",
      milestone: "Process",
      area: "Post-v1.0.0 Scope",
      statement:
        "Add post-v1.0.0 Milestone M12 (v1.1.0: External AI Ingestion Providers, Secret References, and Egress Policy, ADR 0016 + migration 0021) on top of verified v1.0.0 (M11).",
      rationale:
        "Keeps v1.0.0 production-readiness tag clean while delivering safe per-stage external AI routing, reference-only secrets, and SSRF/PII egress controls.",
      alternatives: "Fold external AI ingestion providers into M11 v1.0.0 or postpone past v1.1.0",
      chosenImpact: "Clean v1.0.0 baseline plus hardened v1.1.0 external AI ingestion capabilities.",
      alternativeImpact:
        "Cramming external AI egress policy and SSRF handlers into M11 delays v1.0.0 release readiness and blurs audit boundaries.",
      source: "coordinator session (not in repo)",
      inferred: true
    }
  ],

  // ===========================================================================
  // Known Gaps (4 itemized groups: M1, M2, M3, M5 — verbatim bullets)
  // ===========================================================================
  knownGaps: [
    {
      milestone: "M1",
      title: "Known Gaps & Follow-Ups (M1)",
      source: "docs/assumptions-and-decisions.md",
      items: [
        "**No remote push / CI execution yet (`A-01`, `A-44`, `A-45`):** Local git branches and tags (`v0.1.0` at `00c4601`) have not been pushed to `origin`, so `.github/workflows/ci.yml` has not run on GitHub Actions yet.",
        "**Encrypted PDF test coverage (`A-25`):** `PdfPigDocumentParser` handles `PdfDocumentEncryptedException` and returns a safe failure message, but `PdfPig`'s `PdfDocumentBuilder` cannot emit encrypted PDFs, so that branch is not exercised by an automated test.",
        "**S3 provider integration (`A-18`):** `S3BlobStore` is unit-tested against a `DispatchProxy` fake `IAmazonS3`; live SeaweedFS integration testing is deferred.",
        "**Orphan blob bytes on rollback (`A-21`, `A-31`):** `PutAsync` writes blob bytes before the DB transaction commits, and `BlobGarbageCollector` deletes bytes post-commit. Rare orphan files on disk can be reclaimed by a future disk-vs-DB sweep."
      ]
    },
    {
      milestone: "M2",
      title: "Known Gaps & Follow-Ups (M2)",
      source: "docs/assumptions-and-decisions.md",
      items: [
        "**No OCR for scanned PDFs (`FR-ING-4`):** M2 assumes digital selectable-text PDFs; scanned PDFs route to `NeedsOcr` (OCR planned for M7).",
        "**Benchmark sample sizes:** Synthetic `MetadataAccuracyBenchmark` runs against 8 drawings across 2 templates (`100%` per-field accuracy), 1 specification (`n=1`), and 2 certificates (`n=2`); broader template variety will be added in M6 (`FR-EVAL-2`).",
        "**Pre-M4 authorization:** Review queue and admin chunk endpoints are dev-gated (`EnableAdminEndpoints`) and enforce document-level ACLs using `DevelopmentPrincipals` until Keycloak/OIDC authentication lands in M4.",
        "**Deferred M6 compliance features:** Hash-chained tamper-evident audit logging (`NFR-SEC-4`) and automated PII redaction (`NFR-PRIV-1`, using M2's `IsPersonalData` flags) are deferred to M6.",
        "**Playwright smoke test:** The US-4 Playwright smoke test (`web/e2e/us4-pump-skid.spec.ts`) executes against a mocked API (`page.route`) in headless Chromium; live Compose full-stack browser e2e is unverified/deferred."
      ]
    },
    {
      milestone: "M3",
      title: "Known Gaps & Follow-Ups (M3)",
      source: "docs/assumptions-and-decisions.md",
      items: [
        "**ONNX model volume provisioning:** `scripts/download-reranker-model.ps1` provisions quantized `cross-encoder/ms-marco-MiniLM-L6-v2`; operators must mount it read-only and set `Expected*Sha256` before enabling `Reranker:Enabled`.",
        "**Pre-M4 caller identity:** Chat, conversation, and preview endpoints still resolve caller principals from `Hemou:Ingestion:DevelopmentPrincipals` until OIDC/JWT arrives in M4.",
        "**Structured question detection:** `StructuredQuestionDetector` uses deterministic intent rules for certificate-expiry queries; broader multi-index routing arrives in M9.",
        "**Live Compose e2e:** US-1/US-2/US-3 Playwright tests use stubbed routes (`A-M3-10`)."
      ]
    },
    {
      milestone: "M5",
      title: "Known Gaps (M5)",
      source: "docs/assumptions-and-decisions.md",
      items: [
        "**Single-instance SSE replay buffer (`M5-A6`):** Multi-instance API deployments require Postgres `LISTEN/NOTIFY` or a distributed backplane (planned for M11).",
        "**ACL post-filter pagination (`M5-A14`):** `ListApprovalsQuery` post-filters by `IDocumentAclChecker` in the application layer; large approval tables will benefit from a `workflow`-owned ACL projection later.",
        "**Outbox & tamper-evident hash chain:** M5 raises `WriteToolExecuted` / `ApprovalGranted` / `ApprovalRejected` domain events; M6 adds the transactional outbox and hash-chained audit log.",
        "**No background auto-dispatch after restart (`M5-A4`):** Because zero tokens are stored, `AwaitingReauthorization` requires an `Approver` to click **Reauthorize & Retry**.",
        "**Single-node SQLite Mock store (`M5-A2`):** `Hemou.MockInternalApi` is a single-node test/demo double, not a clustered enterprise backend."
      ]
    }
  ],

  // ===========================================================================
  // 14 Real Audit-Hardening Case Studies (CS-01 .. CS-14)
  // ===========================================================================
  auditLessons: [
    {
      id: "CS-01",
      milestone: "M1",
      title: "SKIP LOCKED Split-Brain Job Overwrites -> lease_token UUID Fencing",
      bugOrRisk:
        "In Postgres FOR UPDATE SKIP LOCKED job claiming, a stalled worker whose stale heartbeat expires can wake up after another worker reclaims the job and overwrite progress, counters, or final status (split-brain).",
      brokenAlternativeImpact:
        "Without a fenced lease token on every mutation, the zombie worker corrupts job counters (inflating ProcessedCount/FailedCount on requeue) and can mark a newly claimed job Failed/Completed concurrently.",
      chosenFix:
        "Added lease_token UUID in migration 0002_job_lease_token.sql, a background renewal loop (LeaseRenewalIntervalSeconds < StaleJobTimeoutSeconds), per-attempt counter reset on Requeue, and SQL fencing predicates (WHERE id = @id AND lease_token = @token AND status = 'Running') across progress, completion, failure, and VerifyLeaseInTransactionAsync.",
      chosenFixImpact:
        "A worker that loses its lease cancels immediately and is strictly blocked by PostgreSQL from mutating job state or committing stale documents.",
      evidenceRefs: [
        "docs/adr/0005-postgres-skip-locked-queue.md",
        "src/Hemou.Infrastructure/Persistence/Migrations/0002_job_lease_token.sql",
        "src/Hemou.Domain/Knowledge/IngestionJob.cs",
        "src/Hemou.Infrastructure/Knowledge/Ingestion/EfIngestionJobRepository.cs",
        "src/Hemou.Infrastructure/Knowledge/Ingestion/IngestionWorker.cs",
        "tests/Hemou.Domain.Tests/IngestionJobTests.cs"
      ]
    },
    {
      id: "CS-02",
      milestone: "M1",
      title: "Oversized Unbroken Token Overflowing Embedding Budget -> Binary-Search Word Splitting",
      bugOrRisk:
        "StructureAwareChunker splits primarily on whitespace and structural boundaries; an unbroken token (base64 blob, long URL, hex dump) exceeding MaxTokens can still blow past the embedding model's context limit.",
      brokenAlternativeImpact:
        "Sending an oversized chunk to Ollama fails the embedding batch or silently truncates trailing text, while naive word truncation permanently drops document data.",
      chosenFix:
        "Implemented binary-search character slicing bounded by ITokenCounter inside StructureAwareChunker (A-50) so any oversized whitespace-free token is split deterministically across consecutive chunks.",
      chosenFixImpact:
        "Guarantees zero chunks ever exceed MaxTokens while preserving 100% of document content losslessly across adjacent chunks.",
      evidenceRefs: [
        "docs/assumptions-and-decisions.md",
        "src/Hemou.Infrastructure/Knowledge/Chunking/StructureAwareChunker.cs"
      ]
    },
    {
      id: "CS-03",
      milestone: "M2",
      title: "40P01 Concurrent Revision Deadlocks & Lost Human Corrections -> Sorted Advisory Locks + ReloadFreshAsync",
      bugOrRisk:
        "Concurrent ingestion/reprocessing of sibling drawing revisions and concurrent SubmitReviewDecision corrections could acquire Postgres advisory locks out of order (causing 40P01 deadlocks) or overwrite human-corrected fields and ACL edits made while parsing/embedding ran.",
      brokenAlternativeImpact:
        "Out-of-order locking crashes workers with 40P01 deadlocks, and writing stale in-memory Document snapshots after slow embedding silently wipes human review corrections or newly applied ACL overrides.",
      chosenFix:
        "Established a strict lock hierarchy (M2-A9, ADR-0006): ingest/reprocess run parse/classify/extract/embed in memory first, then call AcquireRevisionLocksAsync (pg_advisory_xact_lock in sorted ordinal order across old and candidate identity keys) followed by ReloadFreshAsync (reapplying pending content/ACL updates and rebuilding projections if human-corrected fields changed). Review decisions acquire locks first, and DeleteMissingDocumentAsync locks the group and calls RecomputeGroupAfterDeletionAsync (M2-A10).",
      chosenFixImpact:
        "Eliminates 40P01 deadlocks, preserves human corrections and ACL updates under concurrency, and keeps revision_groups.current_document_id consistent across moves and deletions.",
      evidenceRefs: [
        "docs/adr/0006-layered-document-intelligence.md",
        "src/Hemou.Infrastructure/Knowledge/Revisions/RevisionGroupingService.cs",
        "src/Hemou.Application/Knowledge/IngestDocumentService.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0005_deferrable_current_revision_constraint.sql",
        "tests/Hemou.Infrastructure.Tests/RevisionGroupingIntegrationTests.cs"
      ]
    },
    {
      id: "CS-04",
      milestone: "M3",
      title: "ONNX Cold-Init Semaphore Leak on Timeout/Cancel & <1% GIN vs HNSW Planner Crossover",
      bugOrRisk:
        "Two M3 retrieval risks: (1) if OnnxCrossEncoderReranker timed out or cancelled while Task.Run was still executing cold ONNX session init/scoring, releasing SemaphoreSlim early allowed overlapping ONNX executions (or leaked slots); (2) at <1% ACL selectivity in 100k chunks, Postgres's cost planner naturally switches from HNSW to the allowed_principals GIN bitmap scan.",
      brokenAlternativeImpact:
        "Early semaphore release lets multiple CPU-heavy ONNX InferenceSessions run concurrently and OOM the 4.8 GB container; meanwhile, testing only <1% selectivity fails to exercise the HNSW iterative-scan and UsedExactFallback path.",
      chosenFix:
        "In OnnxCrossEncoderReranker, when OperationCanceledException fires while scoringTask is still running, handedOffToContinuation defers _concurrencyGate.Release() to scoringTask.ContinueWith instead of releasing in finally. For retrieval testing (A-M3-04), AcM3_2 explicitly verifies both 100k chunks at 0.5% selectivity (GIN bitmap + EXPLAIN HNSW eligibility) and 20k chunks at ~12.5% selectivity (natural HNSW iterative scan + UsedExactFallback).",
      chosenFixImpact:
        "Bound MaxConcurrency strictly holds even under timeouts/cancellations, and both extreme-selectivity GIN and natural HNSW iterative-scan + fallback paths are proven leak-free.",
      evidenceRefs: [
        "docs/adr/0007-hybrid-retrieval-and-cited-answers.md",
        "src/Hemou.Infrastructure/Retrieval/Reranking/OnnxCrossEncoderReranker.cs",
        "src/Hemou.Infrastructure/Retrieval/Reranking/OnnxCrossEncoderScorer.cs",
        "src/Hemou.Infrastructure/Retrieval/PostgresHybridSearchReadStore.cs",
        "tests/Hemou.Infrastructure.Tests/OnnxCrossEncoderRerankerTests.cs",
        "tests/Hemou.Infrastructure.Tests/HybridSearchIntegrationTests.cs"
      ]
    },
    {
      id: "CS-05",
      milestone: "M4",
      title: "Transitive OSMFEULA License in JsonSchema.Net -> Pure-BCL System.Text.Json Validator",
      bugOrRisk:
        "Adding JsonSchema.Net for AI tool argument validation pulled in transitive dependencies governed by OSMFEULA commercial license terms, violating Hemou's permissive-OSS-only policy.",
      brokenAlternativeImpact:
        "Shipping OSMFEULA-licensed packages introduces commercial licensing exposure into an Apache-2.0/MIT enterprise portfolio.",
      chosenFix:
        "Removed JsonSchema.Net completely during M4 audit remediation and replaced it with zero-dependency pure-BCL System.Text.Json JsonSchemaToolArgumentValidator plus ToolSchemaStartupValidator that fails closed on unknown schema keywords at startup (LA-16).",
      chosenFixImpact:
        "Zero external JSON-schema dependencies, deterministic fail-closed validation on malformed LLM arguments, and full permissive license compliance.",
      evidenceRefs: [
        "docs/adr/0008-oidc-jwt-passthrough-and-rbac.md",
        "docs/assumptions-and-decisions.md",
        "src/Hemou.Infrastructure/Workflow/JsonSchemaToolArgumentValidator.cs",
        "src/Hemou.Infrastructure/Workflow/ToolSchemaStartupValidator.cs",
        "tests/Hemou.Application.Tests/JsonSchemaToolArgumentValidatorTests.cs"
      ]
    },
    {
      id: "CS-06",
      milestone: "M4/M5",
      title: "Post-Tool Prompt Overflow & EditAndApprove Stale Confirmation / dispatch_attempted_at Post-Expiry Race",
      bugOrRisk:
        "Three related M4/M5 risks: (1) large tool outputs appended post-retrieval could exceed num_ctx 4096; (2) concurrent EditAndApprove or target ETag drift could let a stale Approve/Confirm execute mutated args; (3) post-expiry recovery could accidentally initiate a first HTTP write after ExpiresAtUtc.",
      brokenAlternativeImpact:
        "Unbounded tool output truncates system/security framing or crashes Ollama; unbound decisions execute unreviewed edits; naive reauthorization allows expired approvals to execute brand-new mutations.",
      chosenFix:
        "Added Hemou:Chat:MaxToolResultTokens (1024) + post-tool re-budgeting in StreamChatReplyHandler (truncating inside nonce delimiters first while preserving system framing). Bound all M5 decision/reauthorize requests to ExpectedRowVersion + ExpectedPayloadHash (returning 409 workflow.stale_confirmation, M5-A16), and added dispatch_attempted_at in migration 0009 (M5-A17) so expired never-dispatched requests cannot start a first write while already-dispatched requests can reconcile idempotently.",
      chosenFixImpact:
        "Preserves prompt security boundaries under large tool outputs, stops stale-diff executions, and enforces strict approval expiry without breaking crash recovery.",
      evidenceRefs: [
        "docs/adr/0009-agent-framework-workflows-and-approval-gates.md",
        "src/Hemou.Application/Conversation/StreamChatReplyHandler.cs",
        "src/Hemou.Application/Conversation/PromptTokenBudgetAllocator.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0009_workflows_and_approvals.sql",
        "src/Hemou.Infrastructure/Workflow/Persistence/EfApprovalRequestRepository.cs",
        "tests/Hemou.Domain.Tests/ApprovalRequestTests.cs",
        "tests/Hemou.Security.Tests/WorkflowApprovalSecurityTests.cs"
      ]
    },
    {
      id: "CS-07",
      milestone: "M6",
      title: "BIGSERIAL Rollback Gap Ambiguity -> Advisory-Locked head+1 Sequence",
      bugOrRisk:
        "Using PostgreSQL BIGSERIAL for audit.audit_entries.sequence_number leaves permanent sequence gaps whenever an insert transaction rolls back.",
      brokenAlternativeImpact:
        "During tamper verification, VerifyAuditChain cannot tell whether a missing sequence number was a harmless rolled-back transaction or malicious row deletion.",
      chosenFix:
        "Allocated sequence_number explicitly as head + 1 under pg_advisory_xact_lock (M6-A1, ADR-0010) seeded from genesis row sequence_number = 0, paired with BEFORE UPDATE OR DELETE and BEFORE TRUNCATE triggers in 0010_outbox_and_audit.sql.",
      chosenFixImpact:
        "Guarantees strictly contiguous 0..N sequence numbers from genesis so any gap unambiguously proves tampering.",
      evidenceRefs: [
        "docs/adr/0010-transactional-outbox-and-hash-chained-audit.md",
        "src/Hemou.Infrastructure/Persistence/Migrations/0010_outbox_and_audit.sql",
        "src/Hemou.Infrastructure/Audit/AuditOutboxConsumer.cs",
        "tests/Hemou.Domain.Tests/AuditChainTests.cs",
        "tests/Hemou.Infrastructure.Tests/AuditAndOutboxIntegrationTests.cs"
      ]
    },
    {
      id: "CS-08",
      milestone: "M7",
      title: "MsgReader MPL Transitive Drop, ZIP->EML->ZIP Lineage Budget Bypass & Linux RLIMIT_AS CoreCLR Crash",
      bugOrRisk:
        "M7 parser hardening uncovered three traps: (1) MsgReader pulled MPL-2.0/MPL-1.1 transitive packages (OpenMcdf, UTF.Unknown); (2) alternating container nesting (ZIP -> EML -> ZIP) could reset per-archive depth/byte counters; (3) Linux ulimit -v (RLIMIT_AS) broke CoreCLR GC virtual address space reservation at startup.",
      brokenAlternativeImpact:
        "MsgReader violates the permissive-only license policy; resetting archive counters across EML/ZIP boundaries permits zip-bomb expansion; RLIMIT_AS causes Hemou.ParseWorker to crash before parsing a single byte on Linux.",
      chosenFix:
        "Dropped MsgReader and kept .msg at L0 (M7-A1, ADR-0011); shared cumulative lineage budgets (MaxDepth, entry count, expanded bytes) across nested ZIP/EML containers in Hemou.ParseWorker; and replaced Linux RLIMIT_AS with ulimit -d (data segment), ulimit -t (CPU), ulimit -f (file size), DOTNET_GCHeapHardLimit, and wall-clock timeouts in IsolatedParseWorkerClient.",
      chosenFixImpact:
        "Maintains strict MIT/Apache-2.0/BSD/MS-PL parser licensing, closes mixed-container zip-bomb bypasses, and runs isolated ParseWorker reliably on both Windows Job Objects and Linux.",
      evidenceRefs: [
        "docs/adr/0011-provider-portability-and-resilience.md",
        "docs/plans/m007-license-scan.md",
        "src/Hemou.ParseWorker/EmailParser.cs",
        "src/Hemou.ParseWorker/ZipArchiveHandler.cs",
        "src/Hemou.Infrastructure/Knowledge/Parsing/IsolatedParseWorkerClient.cs",
        "tests/Hemou.Api.Tests/ParseWorkerIsolationTests.cs",
        "tests/Hemou.Infrastructure.Tests/ParseWorkerAndFormatParsersTests.cs"
      ]
    },
    {
      id: "CS-09",
      milestone: "M7",
      title: "Retrieval Cache Commit-vs-Invalidate Race -> Epoch-Fenced TrySet(key, value, expectedEpoch)",
      bugOrRisk:
        "An in-flight hybrid search query reading before an ACL revocation commit could finish after cache invalidation ran and populate the cache with pre-revocation hits.",
      brokenAlternativeImpact:
        "Subsequent search queries from the same caller principals would receive revoked documents from the cache until TTL expiration.",
      chosenFix:
        "Added monotonic _aclEpoch synchronization inside AclAwareRetrievalCache (ADR-0011): queries capture CurrentEpoch before querying Postgres and store via TrySet(..., expectedEpoch) under _epochLock, while CacheInvalidatingRetrievalProjectionWriter bumps the epoch both before projection writes and after UoW commit.",
      chosenFixImpact:
        "In-flight pre-revocation reads fail the epoch check on TrySet and can never poison the retrieval cache after an ACL revocation.",
      evidenceRefs: [
        "docs/adr/0011-provider-portability-and-resilience.md",
        "src/Hemou.Application/Retrieval/Contracts/IRetrievalCache.cs",
        "src/Hemou.Infrastructure/Caching/AclAwareRetrievalCache.cs",
        "src/Hemou.Infrastructure/Caching/CacheInvalidatingRetrievalProjectionWriter.cs"
      ]
    },
    {
      id: "CS-10",
      milestone: "M8/M9/M10",
      title: "Out-of-Order Outbox Retry Resurrecting Revoked ACLs/Deleted Contracts -> Monotonic acl_version & Durable Tombstones",
      bugOrRisk:
        "Because outbox delivery is at-least-once and retries can arrive out of order, a delayed v1 CodeUnitIndexedV1 or ApiContractIndexedV1 message arriving after a principal revocation or deletion could overwrite newer ACLs or recreate deleted chunks/graph slices.",
      brokenAlternativeImpact:
        "Revoked code units, removed API contracts, or deleted repository graph slices silently reappear in search and GraphRAG responses.",
      chosenFix:
        "Added retrieval-owned guard tables (retrieval.code_repository_acls in 0015, retrieval.api_contract_acls in 0017) and software_knowledge.graph_slices (0019) tracking monotonic acl_version and durable is_deleted = true tombstones. Older/equal-version retries are ignored (SkippedStale), and only a strictly newer acl_version or new entity ID can restore content (M8-A6, M9-A22, M10-A5).",
      chosenFixImpact:
        "Out-of-order outbox retries can never downgrade ACLs or resurrect deleted contracts, code units, or graph slices.",
      evidenceRefs: [
        "docs/adr/0014-postgres-service-graph-and-graphrag.md",
        "src/Hemou.Infrastructure/Persistence/Migrations/0015_retrieval_source_identity_and_code_profile.sql",
        "src/Hemou.Infrastructure/Persistence/Migrations/0017_retrieval_api_specs_profile.sql",
        "src/Hemou.Infrastructure/Persistence/Migrations/0019_service_graph_traversal_and_slices.sql",
        "src/Hemou.Infrastructure/Retrieval/CodeKnowledgeOutboxConsumer.cs",
        "src/Hemou.Infrastructure/Retrieval/ApiContractsOutboxConsumer.cs",
        "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/DapperServiceGraphRepository.cs"
      ]
    },
    {
      id: "CS-11",
      milestone: "M10",
      title: "Repository-Controlled Node Names in System Prompt -> Nonce-Delimited service_graph_impact + CompositeCitationAclVerifier",
      bugOrRisk:
        "Interpolating GraphRAG service/endpoint names into the trusted system prompt allowed malicious repository manifests to inject instructions into system context, and saved graph-edge citations needed history-reload ACL re-verification.",
      brokenAlternativeImpact:
        "Repository-controlled names bypass untrusted-content delimiters for indirect prompt injection, and revoked graph edges could survive inside saved conversation history.",
      chosenFix:
        "Restricted the system prompt to static framing text (StreamChatReplyHandler.GraphImpactFramingPhrase), moved seed and affected-service summaries into a nonce-delimited untrusted_source block (service_graph_impact) in RagPromptBuilder, and registered CompositeCitationAclVerifier to re-check both chunk and graph-edge ACLs via IServiceGraphReadService.FilterAuthorizedEdgeIdsAsync on history reads and follow-ups (M10-A13).",
      chosenFixImpact:
        "Closes prompt-injection paths through GraphRAG node names and ensures revoked graph-edge citations are redacted identically to revoked document chunks.",
      evidenceRefs: [
        "docs/adr/0014-postgres-service-graph-and-graphrag.md",
        "src/Hemou.Application/Conversation/RagPromptBuilder.cs",
        "src/Hemou.Application/Conversation/StreamChatReplyHandler.cs",
        "src/Hemou.Infrastructure/Retrieval/CompositeCitationAclVerifier.cs",
        "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/PostgresServiceGraphReadService.cs",
        "tests/Hemou.Infrastructure.Tests/ServiceGraphImpactIntegrationTests.cs"
      ]
    },
    {
      id: "CS-12",
      milestone: "M11",
      title: "Caddy cap_net_bind_service EPERM Under cap_drop: ALL & DSR Raw sub vs user:sub Principal Mismatch",
      bugOrRisk:
        "Two M11 production-readiness bugs: (1) upstream caddy:2.9-alpine carries a security.capability xattr (cap_net_bind_service) on /usr/bin/caddy, causing Linux kernel exec to fail with EPERM under cap_drop: [ALL] + no-new-privileges; (2) DSR queries filtering only by raw sub missed records persisted under canonical user:<sub> principals.",
      brokenAlternativeImpact:
        "Caddy crashes on startup in hardened production Compose, and GDPR DSR export/deletion silently misses user-owned audit entries, ACLs, or workflow records stored as user:<sub>.",
      chosenFix:
        "Built derived docker/caddy/Dockerfile copying the Caddy binary without the file capability xattr and binding unprivileged ports 8080/8443 (ADR-0015); added DataSubjectPrincipals.ForSubject in Hemou.SharedKernel so DSR deletion/export consumers (AuditDsrDeletionOutboxConsumer, etc.) match both raw sub and canonical user:<sub>.",
      chosenFixImpact:
        "Caddy runs non-root with cap_drop: ALL and no-new-privileges, and DSR erasure/export covers 100% of subject records across both principal formats.",
      evidenceRefs: [
        "docs/adr/0015-production-readiness-and-compliance.md",
        "docker/caddy/Dockerfile",
        "docker/caddy/Caddyfile",
        "src/Hemou.SharedKernel/DataSubjectPrincipals.cs",
        "src/Hemou.Infrastructure/Audit/AuditDsrDeletionOutboxConsumer.cs",
        "tests/Hemou.Api.Tests/DataSubjectRequestEndpointsTests.cs"
      ]
    },
    {
      id: "CS-13",
      milestone: "M12",
      title: "M12 Hardening Sweep: Local-Only Egress Policy, 0021 Secret Cleanup, Global SSRF Routing, BoundedHttpContent & Ollama Exception Sanitization",
      bugOrRisk:
        "Five M12 external-AI security gaps caught in commits 82ce023, 7d4d920, 0386405, 24c9149, and 0cedd35: (1) trusting stored is_external=false allowed non-local endpoints to bypass egress/SSRF rules; (2) pre-existing raw secret_ref rows could linger across migration 0021; (3) global external providers bypassed the SSRF-protected HemouExternalAi client; (4) consumers reading streams directly (like OllamaApiClient) could bypass BoundedResponseReader limits or leak raw HTTP 400/in-stream OllamaException bodies; (5) EnsureSuccessStatusCode embedded upstream ReasonPhrase inside HttpRequestException.",
      brokenAlternativeImpact:
        "Allowed SSRF to RFC1918/metadata IPs via forged is_external=false or global configs, leaked legacy raw API keys or upstream error bodies/ReasonPhrases, and allowed unbounded chunked responses to OOM the API.",
      chosenFix:
        "Added IVerifiedLocalAiProviderPolicy enforcing loopback/TrustedLocalHosts checks regardless of stored is_external (82ce023); cleared non-conforming legacy secret_ref values to NULL in 0021_external_ai_ingestion_providers.sql (7d4d920); routed permitted global external providers through ExternalEndpointValidator + HemouExternalAi (0386405); wrapped every response stream in BoundedHttpContent inside ExternalAiGuardHandler and wrapped external Ollama clients in SanitizingOllamaClient (24c9149); and sanitized HttpRequestException in SanitizingOllamaClient to emit numeric HTTP status only without upstream ReasonPhrase (0cedd35).",
      chosenFixImpact:
        "Closes non-local bypasses, legacy secret retention, global SSRF gaps, chunked-stream DoS, and upstream error/ReasonPhrase leakage across all external AI adapters.",
      evidenceRefs: [
        "docs/adr/0016-external-ai-ingestion-providers-and-egress-policy.md",
        "src/Hemou.Infrastructure/Security/VerifiedLocalAiProviderPolicy.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0021_external_ai_ingestion_providers.sql",
        "src/Hemou.Infrastructure/Ai/IngestionAiProviderRouter.cs",
        "src/Hemou.Infrastructure/Security/ExternalAiGuardHandler.cs",
        "src/Hemou.Infrastructure/Security/BoundedHttpContent.cs",
        "src/Hemou.Infrastructure/Ai/SanitizingOllamaClient.cs",
        "tests/Hemou.Security.Tests/ExternalAiSecurityTests.cs",
        "tests/Hemou.Infrastructure.Tests/ExternalAiIngestionRoutingTests.cs",
        "tests/Hemou.Infrastructure.Tests/Migration0021ExternalAiTests.cs"
      ]
    },
    {
      id: "CS-14",
      milestone: "M12",
      title: "Binary External OCR vs pii_redaction_before_external=true & Durable Pre-Egress Allowed Audit",
      bugOrRisk:
        "Raw page images sent to an external HTTP OCR service cannot be scrubbed by text-based ExternalEgressPiiRedactor, and writing an egress audit record only after an external HTTP call risks unrecorded egress if the process crashes or the DB write fails.",
      brokenAlternativeImpact:
        "Sending unredacted page images containing SSNs/emails/credentials to external OCR violates pii_redaction_before_external=true; post-call-only auditing leaves un-evidenced external data transfers on crash.",
      chosenFix:
        "When pii_redaction_before_external=true, IngestionAiProviderRouter refuses external OCR egress (pii_redaction_requires_local_ocr), falling back to verified-local OCR (FallbackLocal) or failing closed (Denied) unless an admin explicitly opts out on the source. For every permitted external call, ScopedIntegrationEventOutbox.PersistImmediateAsync durably inserts an Allowed ExternalAiIngestionAuditedV1 record before the external HTTP request is sent (failing closed if the audit insert fails), followed by Succeeded/Failed outcome logging (ADR-0016).",
      chosenFixImpact:
        "Guarantees binary images never bypass PII pre-redaction silently and ensures every external AI HTTP egress has a durable pre-flight audit record in Postgres.",
      evidenceRefs: [
        "docs/adr/0016-external-ai-ingestion-providers-and-egress-policy.md",
        "src/Hemou.Application/Security/ExternalAiEgressPolicy.cs",
        "src/Hemou.Infrastructure/Security/ExternalEgressPiiRedactor.cs",
        "src/Hemou.Infrastructure/Ai/IngestionAiProviderRouter.cs",
        "tests/Hemou.Application.Tests/ExternalAiEgressPolicyTests.cs",
        "tests/Hemou.Infrastructure.Tests/ExternalAiIngestionRoutingTests.cs"
      ]
    }
  ]
};

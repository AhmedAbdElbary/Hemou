window.HEMOU_COURSE = window.HEMOU_COURSE || {};

window.HEMOU_COURSE.decisions = {
  adrs: [
    {
      id: "ADR-0001",
      category: "Architecture",
      milestone: "M1",
      title: "DDD & Clean Architecture Modular Monolith",
      context:
        "Hemou began in M0 as a single Hemou.Core project. Starting in M1, durable ingestion, blob storage, parsing, chunking, retrieval projections, document intelligence, workflows, audit, evaluation, and Track B software knowledge all needed strict dependency boundaries without microservice deployment overhead.",
      decision:
        "Split Hemou.Core into five layer assemblies (Hemou.SharedKernel, Hemou.Domain, Hemou.Application, Hemou.Infrastructure, Hemou.Api) organized internally by bounded-context namespaces (Knowledge, Retrieval, Conversation, Workflow, Identity, Audit, Evaluation, SoftwareKnowledge). Enforce inward-only dependencies, Domain/SharedKernel purity (BCL-only, zero framework or vendor SDKs), and cross-context isolation (communicating only through Hemou.Application.<Target>.Contracts) via automated NetArchTest.Rules checks in Hemou.Architecture.Tests.",
      chosenImpact: {
        pros: [
          "Compile-time and test-time enforcement of Domain purity and bounded-context isolation.",
          "Single deployable Hemou.Api host with low operational complexity on the 4.8 GB CPU-only target.",
          "Clean contract seams (Application.*.Contracts) allow extracting a context later without rewriting Domain logic."
        ],
        tradeoffs: [
          "Cross-context state synchronization requires explicit Application contracts (Decision X1) or transactional outbox events rather than direct EF navigation properties.",
          "One-type-per-file and layer conventions increase file count across src/."
        ],
        opsCost: "Zero runtime overhead; single container/process deployment with build-time and CI NetArchTest checks."
      },
      alternatives: [
        {
          name: "Microservices per bounded context",
          rejectedImpact: "Multiplies container RAM overhead, requires distributed coordination/brokers early, and blows past the 4.8 GB local Docker budget."
        },
        {
          name: "Keep single Hemou.Core project without layer enforcement",
          rejectedImpact: "Allows infrastructure SDKs, EF attributes, and cross-context table joins to leak directly into domain logic."
        },
        {
          name: "Separate .csproj per bounded context × 4 layers (30+ projects)",
          rejectedImpact: "Creates excessive Visual Studio/MSBuild project graph bloat while delivering the same boundary guarantees already enforced by NetArchTest namespace rules."
        }
      ],
      reversibility: "Moderate — bounded contexts already communicate through Application.*.Contracts, so any context can be split into its own assembly or host later.",
      codeRefs: [
        "docs/adr/0001-ddd-clean-architecture-modular-monolith.md",
        "docs/domain-model.md",
        "src/Hemou.SharedKernel/AggregateRoot.cs",
        "tests/Hemou.Architecture.Tests/LayerDependencyTests.cs",
        "tests/Hemou.Architecture.Tests/BoundedContextIsolationTests.cs"
      ]
    },
    {
      id: "ADR-0002",
      category: "Architecture",
      milestone: "M1",
      title: "Mediator.SourceGenerator 3.0.2 (MIT)",
      context:
        "Application commands, queries, cross-cutting pipeline behaviors (logging, validation, unit of work), and post-commit domain notifications need a mediator pattern. MediatR v13+ moved to a commercial license, which conflicts with Hemou's permissive-OSS-only policy.",
      decision:
        "Adopt Mediator.Abstractions and Mediator.SourceGenerator 3.0.2 (martinothamar, MIT license). Hemou.Application references only Mediator.Abstractions; Hemou.Api (and integration test hosts) reference Mediator.SourceGenerator so source generation runs in the composition root. Because Mediator.SourceGenerator 3.0.2 rejects open-generic notifications (MSG0005), all domain events are wrapped in a concrete non-generic DomainEventNotification(IDomainEvent).",
      chosenImpact: {
        pros: [
          "MIT-licensed with zero runtime reflection dispatch overhead.",
          "Supports IStreamRequest for SSE streaming chat and clean pipeline behaviors (ValidationBehavior, UnitOfWorkBehavior, LoggingBehavior)."
        ],
        tradeoffs: [
          "No open-generic INotification<T> support (MSG0005), requiring handlers to switch on DomainEventNotification.DomainEvent.",
          "Test hosts that dispatch commands directly must also reference Mediator.SourceGenerator."
        ],
        opsCost: "Zero runtime overhead; compile-time source generation only."
      },
      alternatives: [
        {
          name: "MediatR v13+",
          rejectedImpact: "Commercial license violates Hemou's strict permissive-only OSS policy."
        },
        {
          name: "Custom in-house reflection dispatcher",
          rejectedImpact: "Reinvents pipeline behavior ordering, streaming request dispatch, and DI scanning with extra maintenance burden."
        }
      ],
      reversibility: "Easy — Application handlers only depend on standard IRequest/IRequestHandler/IPublisher abstractions.",
      codeRefs: [
        "docs/adr/0002-mediator-library-choice.md",
        "src/Hemou.Application/DependencyInjection.cs",
        "src/Hemou.Application/Common/DomainEventNotification.cs",
        "src/Hemou.Application/Common/InProcessDomainEventDispatcher.cs",
        "src/Hemou.Api/Program.cs"
      ]
    },
    {
      id: "ADR-0003",
      category: "Persistence",
      milestone: "M1",
      title: "CQRS Persistence: EF Core Write + Dapper Read + DbUp Sole Migrator + Decision X1 Shared UoW",
      context:
        "Write operations mutate rich aggregates (Document, StoredBlob, IngestionJob) with domain invariants, whereas read/search queries need dynamic filtering, pgvector cosine similarity, generated tsvector FTS, and FOR UPDATE SKIP LOCKED. Moreover, Knowledge aggregates and Retrieval projections must commit atomically in PostgreSQL (Decision X1).",
      decision:
        "Use DbUp (dbup-postgresql) as the sole owner of DDL schema migrations via embedded SQL scripts tracked in hemou_meta.schemaversions (EF Core never generates migrations). Persist write-side aggregates via EF Core + Npgsql mapped to per-context schemas (knowledge.*, conversation.*, workflow.*). Execute read queries and Retrieval projection writes (retrieval.*) via Dapper. Share a single NpgsqlConnection and NpgsqlTransaction across EF Core and Dapper within each UoW via EfCoreUnitOfWork + IDbSession (Decision X1).",
      chosenImpact: {
        pros: [
          "Full SQL control for pgvector HNSW indexes, generated tsvector columns, advisory locks, and FOR UPDATE SKIP LOCKED.",
          "Atomic same-transaction commits across Knowledge EF aggregates and Retrieval Dapper projections with zero distributed transaction overhead.",
          "Automated PersistenceSchemaConventionTests verify EF mappings against DbUp schemas and block cross-context SQL joins."
        ],
        tradeoffs: [
          "Developers maintain SQL migration scripts separately from EF Core entity configurations.",
          "SQL queries must be schema-qualified and respect bounded-context isolation rules."
        ],
        opsCost: "Single PostgreSQL 17 + pgvector database; startup migrations gated by Hemou:Persistence:RunMigrationsOnStartup (plus pre-migration backup gate in M11)."
      },
      alternatives: [
        {
          name: "EF Core Code-First Migrations + EF LINQ for all reads",
          rejectedImpact: "Cannot cleanly express partial expression HNSW indexes, advisory locks, iterative scans, or FOR UPDATE SKIP LOCKED without raw SQL workarounds."
        },
        {
          name: "Eventual consistency between Knowledge and Retrieval via outbox",
          rejectedImpact: "Creates race windows where newly ingested, corrected, or ACL-restricted documents appear in library queries before search projections match (violates Decision X1)."
        }
      ],
      reversibility: "Low for core persistence stack, high per query/repository behind Application interfaces.",
      codeRefs: [
        "docs/adr/0003-cqrs-efcore-write-dapper-read-dbup.md",
        "src/Hemou.Infrastructure/Persistence/EfCoreUnitOfWork.cs",
        "src/Hemou.Infrastructure/Persistence/DbSession.cs",
        "src/Hemou.Infrastructure/Persistence/DbMigrationRunner.cs",
        "src/Hemou.Infrastructure/Retrieval/PostgresRetrievalProjectionWriter.cs",
        "tests/Hemou.Architecture.Tests/PersistenceSchemaConventionTests.cs"
      ]
    },
    {
      id: "ADR-0004",
      category: "Storage & Ingestion",
      milestone: "M1",
      title: "Open File-Type Model (L0–L4) & Content-Addressed SHA-256 Blob Store",
      context:
        "Engineering repositories contain mixed formats (PDFs, Markdown, text, CAD, spreadsheets, legacy binaries). Unsupported or not-yet-parsed files must still be tracked and downloadable under ACLs, and duplicate files across folders must not waste storage.",
      decision:
        "Store every ingested file as immutable bytes keyed by SHA-256 content hash behind IBlobStore (LocalFileSystemBlobStore default, S3BlobStore via AWSSDK.S3 for Apache-2.0 SeaweedFS), reference-counted by StoredBlob. Sniff magic bytes (MagicByteContentSniffer) before format resolution (ConfiguredFormatRegistry). Persist unsupported, denied, or disabled formats at L0Stored (status Unsupported) so they remain cataloged by filename/ACL and can be reprocessed directly from the blob store once new parsers ship. Stream downloads strictly through the API after ACL checks with X-Content-Type-Options: nosniff and sanitized RFC 5987 Content-Disposition.",
      chosenImpact: {
        pros: [
          "Automatic byte deduplication across folders and revisions.",
          "Zero data loss on unsupported formats; reprocessing later requires no re-fetch from source systems.",
          "Blob storage paths and hashes are never exposed to clients (no pre-signed S3 URL leaks)."
        ],
        tradeoffs: [
          "Blob writes occur before DB commit, so rare transaction rollbacks can leave unreferenced bytes until a disk-vs-DB sweep runs.",
          "API-proxied downloads pass file bytes through Hemou.Api instead of offloading to pre-signed URLs."
        ],
        opsCost: "Local filesystem volume or optional SeaweedFS S3 container; BlobGarbageCollector cleans reference_count=0 blobs post-commit."
      },
      alternatives: [
        {
          name: "Skip or reject unsupported file types during ingestion",
          rejectedImpact: "Silently hides CAD/legacy engineering files from discovery and forces full source re-crawls whenever parser support expands."
        },
        {
          name: "Direct pre-signed S3 URLs for downloads",
          rejectedImpact: "Weakens ACL enforcement/auditability at download time and violates NFR-SEC-3 (never expose internal blob store)."
        }
      ],
      reversibility: "Easy — IBlobStore abstracts LocalFS and S3BlobStore behind configuration without altering StoredBlob domain logic.",
      codeRefs: [
        "docs/adr/0004-open-file-model-blob-store.md",
        "src/Hemou.Domain/Knowledge/StoredBlob.cs",
        "src/Hemou.Infrastructure/Knowledge/Storage/LocalFileSystemBlobStore.cs",
        "src/Hemou.Infrastructure/Knowledge/Storage/S3BlobStore.cs",
        "src/Hemou.Infrastructure/Knowledge/Storage/BlobGarbageCollector.cs",
        "src/Hemou.Infrastructure/Knowledge/Formats/MagicByteContentSniffer.cs",
        "src/Hemou.Infrastructure/Knowledge/Formats/ConfiguredFormatRegistry.cs"
      ]
    },
    {
      id: "ADR-0005",
      category: "Ingestion Queue",
      milestone: "M1",
      title: "PostgreSQL FOR UPDATE SKIP LOCKED Queue & lease_token Fencing",
      context:
        "Ingestion jobs must survive API and worker restarts, enforce at most one active job per source, prevent two workers from claiming the same job, and recover cleanly from mid-job crashes without adding an external message broker in M1.",
      decision:
        "Persist IngestionJob rows in knowledge.ingestion_jobs with a partial unique index ON (source) WHERE status IN ('Queued', 'Running'). Claim jobs via SELECT ... WHERE status = 'Queued' OR (status = 'Running' AND heartbeat_at < @staleCutoff) ORDER BY requested_at FOR UPDATE SKIP LOCKED LIMIT 1, assigning a fresh lease_token UUID (0002_job_lease_token.sql). A background renewal loop refreshes heartbeats while all progress, completion, failure, and per-document commit paths fence SQL predicates with WHERE id=@id AND lease_token=@token AND status='Running'. IngestionWakeupChannel (bounded Channel<bool>) serves solely as a low-latency wake-up hint.",
      chosenImpact: {
        pros: [
          "Zero external broker/scheduler infrastructure beyond PostgreSQL.",
          "Split-brain overwrites and post-crash counter inflation are prevented by lease_token fencing and per-attempt counter resets.",
          "Unchanged files are skipped with 0 embedding calls on crash recovery."
        ],
        tradeoffs: [
          "DB polling fallback interval applies if an in-memory wakeup signal is missed across restarts.",
          "Queue throughput is bounded by PostgreSQL row locking rather than a dedicated partitioned broker."
        ],
        opsCost: "No extra containers; uses existing PostgreSQL connection pool and lightweight heartbeat updates."
      },
      alternatives: [
        {
          name: "In-memory Channel<IngestionJob> queue only",
          rejectedImpact: "Loses queued jobs on API restart and provides no crash recovery or multi-worker mutual exclusion."
        },
        {
          name: "RabbitMQ / Redis / Hangfire external broker",
          rejectedImpact: "Adds operational footprint, RAM consumption, and extra licensing/backup surface unnecessary for Hemou's ingestion volume."
        }
      ],
      reversibility: "Moderate — job claiming is encapsulated in IIngestionJobRepository and IngestionWorker.",
      codeRefs: [
        "docs/adr/0005-postgres-skip-locked-queue.md",
        "src/Hemou.Domain/Knowledge/IngestionJob.cs",
        "src/Hemou.Infrastructure/Knowledge/Ingestion/EfIngestionJobRepository.cs",
        "src/Hemou.Infrastructure/Knowledge/Ingestion/IngestionWorker.cs",
        "src/Hemou.Infrastructure/Knowledge/Ingestion/IngestionWakeupChannel.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0002_job_lease_token.sql"
      ]
    },
    {
      id: "ADR-0006",
      category: "Document Intelligence",
      milestone: "M2",
      title: "Layered Document Intelligence, Verbatim Grounding & Atomic Revision Sync",
      context:
        "M2 moves Hemou from generic L2 text chunks to L3 typed engineering knowledge (drawings, technical specifications, material/test certificates). Small local 3B models (llama3.2:3b) are slow and prone to hallucinated JSON on complex title blocks, while concurrent ingestion of drawing revisions can race on is_current_revision and desynchronize Knowledge from Retrieval.",
      decision:
        "Load document types, classifier rules, field schemas (with IsPersonalData PII flags), and normalized 0..1 title-block zone templates from Hemou:DocumentIntelligence with ValidateOnStart. Run cheapest-first classification (ConfigRule -> FeatureScore -> LlmFallback) and layered extraction (ZoneTemplate -> type-specific -> LabelPosition -> FieldValidatorRegistry -> LlmRegionFallbackExtractor). Require LLM extractions to pass contiguous whole-token sequence grounding against region text AND field validators; never overwrite IsHumanCorrected fields and reject forbidden ACL keys. Guard single current revision with a DEFERRABLE INITIALLY DEFERRED exclusion constraint (ex_documents_single_current) and sorted-key pg_advisory_xact_lock hierarchy (ingest embeds in memory first, then locks + ReloadFreshAsync; review decisions lock first) inside Decision X1.",
      chosenImpact: {
        pros: [
          "Known drawing templates extract at 100% accuracy with zero LLM calls.",
          "Whole-token grounding prevents partial-token hallucinations (e.g., matching 'A' inside 'ARRANGEMENT'); adversarial document text cannot mutate ACLs.",
          "Zero 40P01 deadlocks and zero Knowledge-to-Retrieval drift across concurrent reprocess and human review decisions."
        ],
        tradeoffs: [
          "Adding new drawing title-block layouts requires adding normalized zone template config (or routing to NeedsReview).",
          "In-memory embed before lock acquisition can discard work if a concurrent review changed human-corrected fields (handled by ReloadFreshAsync rebuild)."
        ],
        opsCost: "No extra containers; uses PostgreSQL btree_gist extension for the deferrable exclusion constraint."
      },
      alternatives: [
        {
          name: "LLM-only extraction for every document",
          rejectedImpact: "Too slow on CPU-only llama3.2:3b and introduces ungrounded field hallucinations on dense title blocks."
        },
        {
          name: "Non-deferrable partial unique index for is_current_revision",
          rejectedImpact: "EF Core orders same-table UPDATE statements by primary key, causing transient duplicate-current violations when flipping revisions within one transaction."
        }
      ],
      reversibility: "Moderate — extraction pipeline stages are composable behind IMetadataExtractor; lock ordering is localized to RevisionGroupingService and SubmitReviewDecisionHandler.",
      codeRefs: [
        "docs/adr/0006-layered-document-intelligence.md",
        "src/Hemou.Infrastructure/Knowledge/Classification/LayeredDocumentClassifier.cs",
        "src/Hemou.Infrastructure/Knowledge/Extraction/LayeredMetadataExtractor.cs",
        "src/Hemou.Infrastructure/Knowledge/Extraction/LlmRegionFallbackExtractor.cs",
        "src/Hemou.Infrastructure/Knowledge/Revisions/RevisionGroupingService.cs",
        "src/Hemou.Application/Knowledge/Review/SubmitReviewDecisionHandler.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0005_deferrable_current_revision_constraint.sql"
      ]
    },
    {
      id: "ADR-0007",
      category: "Retrieval & Chat",
      milestone: "M3",
      title: "Hybrid Retrieval, Rank-Only RRF (k=60), ONNX Reranker & Separate AbstentionPolicy",
      context:
        "Engineering Q&A demands high recall for both semantic questions and exact clause/tag lookups, strict SQL ACL pre-filtering with zero existence leaks, SQL-injection-safe structured metadata queries, and verifiable inline citations.",
      decision:
        "Extend IRetrievalProjectionWriter (Decision X1) to maintain retrieval.document_metadata atomically alongside retrieval.chunks (zero cross-context joins into knowledge.*). Index docs chunks with a partial HNSW index ix_retrieval_chunks_docs_hnsw (WHERE index_profile = 'docs' AND vector_dims(embedding) = 1024). In PostgresHybridSearchReadStore, filter allowed_principals && @principals BEFORE ranking, set transaction-local hnsw.iterative_scan = strict_order with bounded ef_search/max_scan_tuples and exact-scan fallback, and run websearch_to_tsquery FTS on ix_retrieval_chunks_tsv_gin. Fuse with 1-based RRF (k=60), optionally rerank with local quantized ONNX cross-encoder (ms-marco-MiniLM-L6-v2, SHA-256 verified, timeout fallback to RRF), and decide abstention in AbstentionPolicy from reranker logit or vector+FTS thresholds—never from RRF scores. Wrap evidence in nonce-tagged <untrusted_source nonce=\"...\"> delimiters and re-verify citation ACLs on history reload.",
      chosenImpact: {
        pros: [
          "High recall even under selective ACLs (<1% selectivity) via iterative HNSW + exact fallback without leaking unauthorized documents.",
          "Deterministic, offline-capable reranking with graceful timeout degradation back to RRF order.",
          "Revoked ACLs immediately redact historical chat citations on reload."
        ],
        tradeoffs: [
          "Reranker model weights must be provisioned offline via scripts/download-reranker-model.ps1 with pinned SHA-256 hashes before enabling Reranker:Enabled.",
          "Separate retrieval.document_metadata projection duplicates filterable fields from Knowledge."
        ],
        opsCost: "Single PostgreSQL instance; optional ~90 MB ONNX Runtime model in memory when reranker is enabled."
      },
      alternatives: [
        {
          name: "Post-filter ACLs in C# after top-K vector search",
          rejectedImpact: "Low-selectivity callers receive zero results when top-K is dominated by unauthorized chunks, and timing/count differences leak existence."
        },
        {
          name: "Abstain using RRF score thresholds",
          rejectedImpact: "RRF scores depend only on rank positions (1/(60+rank)), not semantic relevance, causing false passes on irrelevant top-1 chunks."
        }
      ],
      reversibility: "Easy per component — IReranker, AbstentionPolicy, and IHybridSearchReadStore are clean Application/Infrastructure ports.",
      codeRefs: [
        "docs/adr/0007-hybrid-retrieval-and-cited-answers.md",
        "src/Hemou.Infrastructure/Retrieval/PostgresHybridSearchReadStore.cs",
        "src/Hemou.Application/Retrieval/RrfFusionRanker.cs",
        "src/Hemou.Infrastructure/Retrieval/Reranking/OnnxCrossEncoderReranker.cs",
        "src/Hemou.Application/Conversation/AbstentionPolicy.cs",
        "src/Hemou.Application/Conversation/RagPromptBuilder.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0006_hybrid_retrieval_and_conversations.sql"
      ]
    },
    {
      id: "ADR-0008",
      category: "Security & Auth",
      milestone: "M4",
      title: "OIDC/PKCE S256 Header-Only Auth, 5-Role RBAC + Content-ACL Separation & User-Delegated JWT Forwarding",
      context:
        "M1–M3 relied on a development-only EnableAdminEndpoints / DevelopmentPrincipals gate. M4 introduces production OIDC authentication (Keycloak locally), 5-role RBAC, per-user conversation isolation, and read-only enterprise tool execution without confused-deputy privilege escalation.",
      decision:
        "Authenticate the Angular SPA via angular-auth-oidc-client (MIT) using Authorization Code + PKCE (S256). Require explicit Authorization: Bearer headers on all API and fetch() SSE calls (forbid EventSource and query-string tokens). Validate issuer, audience (ValidateAudience = true always), signature, and expiry (30s skew). Map five realm_access.roles (Reader, Engineer, DocumentController, Approver, Admin) to ASP.NET Core policies while keeping Admin subject to document-level ACLs (404 Not Found on unauthorized reads unless explicitly overridden via audited PUT /api/knowledge/documents/{id}/acl). Bind conversations to user:{sub}. Validate tool calls with pure-BCL System.Text.Json (JsonSchemaToolArgumentValidator) and forward the caller's token via PassThrough or Rfc8693TokenExchangeStrategy—never a service account.",
      chosenImpact: {
        pros: [
          "Zero confused-deputy privilege escalation: downstream APIs enforce the human user's own scopes and audience.",
          "Zero bearer tokens in URLs, query strings, or server logs.",
          "Explicit separation between RBAC endpoint capability and document-level content ACLs."
        ],
        tradeoffs: [
          "Browser SSE requires fetch() + ReadableStream parsing instead of native EventSource.",
          "Admins cannot silently read restricted documents without an audited ACL override."
        ],
        opsCost: "Adds Keycloak 26.1.4 (Apache-2.0) container in local/prod identity topology; zero commercial IAM dependencies."
      },
      alternatives: [
        {
          name: "Service-account client credentials for downstream tool calls",
          rejectedImpact: "Creates a classic confused-deputy vulnerability where low-privilege users could query restricted enterprise records via the LLM."
        },
        {
          name: "Grant Admin automatic bypass of document ACLs",
          rejectedImpact: "Violates least-privilege engineering confidentiality requirements and removes auditability of sensitive document access."
        }
      ],
      reversibility: "Moderate — OIDC authority and TokenForwardingMode (PassThrough vs Rfc8693) are configuration-driven.",
      codeRefs: [
        "docs/adr/0008-oidc-jwt-passthrough-and-rbac.md",
        "src/Hemou.Infrastructure/Identity/HemouAuthorizationPolicies.cs",
        "src/Hemou.Infrastructure/Identity/KeycloakJwtClaimsHelper.cs",
        "src/Hemou.Infrastructure/Workflow/JsonSchemaToolArgumentValidator.cs",
        "src/Hemou.Infrastructure/Workflow/MockInternalApiClient.cs",
        "src/Hemou.Infrastructure/Workflow/Rfc8693TokenExchangeStrategy.cs",
        "web/src/app/core/auth/auth.service.ts"
      ]
    },
    {
      id: "ADR-0009",
      category: "Workflows & Approvals",
      milestone: "M5",
      title: "Microsoft Agent Framework RequestPort Workflows, Hard DispatchPending Gate & Zero-Token Crash Recovery",
      context:
        "M5 introduces Write-classified tools (create_change_request, update_work_order) for multi-step workflows. Write actions must never execute without explicit human approval, must enforce separation of duties and expiry, must execute at most once across crashes/timeouts, and must never persist bearer or refresh tokens.",
      decision:
        "Encapsulate Microsoft.Agents.AI.Workflows (1.28.0, MIT) inside Hemou.Infrastructure behind IWorkflowRunner using a 2-executor + RequestPort('approval') graph that checkpoints AF state into workflow.workflow_runs.serialized_agent_state (enforcing a recursive property-name denylist and JWT-pattern rejection). Enforce in ApprovalWriteToolExecutor that only ApprovalRequest in DispatchPending can dispatch. Bind all decisions to ExpectedRowVersion + ExpectedPayloadHash (409 workflow.stale_confirmation on mismatch), check Approver role + write scope + IDocumentAclChecker + Separation of Duties + live ETag drift, and atomically claim via EfApprovalRequestRepository.TryClaimAsync (row_version concurrency) before HTTP dispatch. On crash/401/timeout, transition to AwaitingReauthorization (never auto-dispatch because zero tokens are stored); use CancellationToken.None for HTTP dispatch and persistent SQLite idempotency + If-Match ETags in Hemou.MockInternalApi.",
      chosenImpact: {
        pros: [
          "Zero unapproved writes, zero double-executions, and zero persisted bearer/refresh tokens.",
          "Genuine pause/resume across API restarts using RequestPort checkpoints and idempotent downstream replay.",
          "Per-event ACL and JWT exp re-verification on GET /api/approvals/stream SSE."
        ],
        tradeoffs: [
          "Interrupted dispatches require an Approver to click Reauthorize & Retry with a fresh JWT (cannot auto-resume in background).",
          "In-process bounded 256-event SSE replay buffer (InMemoryApprovalEventBroadcaster) is single-instance only."
        ],
        opsCost: "No extra broker; adds workflow.* tables (0009_workflows_and_approvals.sql) and SQLite persistence in MockInternalApi."
      },
      alternatives: [
        {
          name: "Store encrypted OAuth refresh tokens to auto-retry writes after restart",
          rejectedImpact: "Creates high-value token custody risk and violates the zero-persisted-token security invariant."
        },
        {
          name: "Expose Microsoft.Agents.AI.Workflows types in Hemou.Domain/Application",
          rejectedImpact: "Couples core business invariants to fast-moving preview agent SDK types."
        }
      ],
      reversibility: "Moderate — IWorkflowRunner decouples the AF graph from Domain/Application state machines.",
      codeRefs: [
        "docs/adr/0009-agent-framework-workflows-and-approval-gates.md",
        "src/Hemou.Domain/Workflow/ApprovalRequest.cs",
        "src/Hemou.Domain/Workflow/WorkflowRun.cs",
        "src/Hemou.Infrastructure/Workflow/AgentFrameworkWorkflowRunner.cs",
        "src/Hemou.Application/Workflow/DecideApprovalHandler.cs",
        "src/Hemou.Infrastructure/Workflow/WorkflowStartupRecoveryHostedService.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0009_workflows_and_approvals.sql"
      ]
    },
    {
      id: "ADR-0010",
      category: "Audit & Observability",
      milestone: "M6",
      title: "Transactional Outbox, Advisory-Locked head+1 Hash-Chained Audit, OTel GenAI v1.36.0 & Honest Evaluation",
      context:
        "Enterprise governance requires a tamper-evident audit chain (FR-AUD-1–3), PII redaction and payload retention (NFR-PRIV-1), OpenTelemetry tracing/metrics without leaking secrets or prompts (NFR-OBS-1), and an automated evaluation suite that never misleads CI or operators (FR-EVAL-1–3).",
      decision:
        "Buffer outbox events via OutboxUnitOfWorkDecorator and flush to hemou_meta.outbox_messages on the same NpgsqlTransaction before commit. Dispatch via FOR UPDATE SKIP LOCKED + claim_token lease with deduplication in hemou_meta.outbox_consumer_dedupe. Append audit.audit_entries using explicit head + 1 sequence_number under pg_advisory_xact_lock (avoiding BIGSERIAL rollback gaps), length-prefixed SHA-256 chaining (AuditCanonicalSerializer), and unconditional BEFORE UPDATE/DELETE/TRUNCATE triggers. Separate PII-redacted payloads into audit.audit_payloads so AuditRetentionWorker can purge expired rows while AuditChainVerifier still validates envelopes (ValidPayloadExpired). Instrument AI via Microsoft.Extensions.AI 11.0.1 OTel GenAI v1.36.0 (CaptureGenAiContent=false) + scrubbing processors. Enforce MetricOutcome (Passed, Failed, Unmeasured, Diagnostic) so unmeasured CI smoke metrics never report Passed.",
      chosenImpact: {
        pros: [
          "Strictly contiguous 0..N hash chain from genesis; any row deletion or tamper breaks verification deterministically.",
          "Payload retention/erasure never invalidates the cryptographic envelope chain.",
          "Zero prompt, document, or JWT leakage in OTel spans/logs, and honest CI evaluation gates."
        ],
        tradeoffs: [
          "Global advisory lock serializes audit entry appends (fine at Hemou's throughput, not suited for massive parallel audit ingestion).",
          "Deterministic CI eval-smoke freezes embeddings and marks LLM-as-judge metrics Unmeasured/Diagnostic."
        ],
        opsCost: "Background OutboxDispatcherService and AuditRetentionWorker hosted services inside Hemou.Api."
      },
      alternatives: [
        {
          name: "PostgreSQL BIGSERIAL for audit sequence_number",
          rejectedImpact: "Rolled-back transactions leave sequence gaps indistinguishable from malicious row deletions."
        },
        {
          name: "Store full payloads inline in immutable audit_entries",
          rejectedImpact: "Prevents GDPR retention purging and PII tombstoning without breaking append-only immutability triggers."
        }
      ],
      reversibility: "Low for audit chain format (cryptographic schema), easy for OTel exporters and eval thresholds.",
      codeRefs: [
        "docs/adr/0010-transactional-outbox-and-hash-chained-audit.md",
        "src/Hemou.Infrastructure/Outbox/OutboxUnitOfWorkDecorator.cs",
        "src/Hemou.Infrastructure/Outbox/OutboxDispatcherService.cs",
        "src/Hemou.Infrastructure/Audit/AuditOutboxConsumer.cs",
        "src/Hemou.Domain/Audit/AuditCanonicalSerializer.cs",
        "src/Hemou.Api/SensitiveDataScrubbingProcessor.cs",
        "src/Hemou.Domain/Evaluation/MetricOutcome.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0010_outbox_and_audit.sql"
      ]
    },
    {
      id: "ADR-0011",
      category: "Resilience & Portability",
      milestone: "M7",
      title: "Config-Only AI Swap, SeaweedFS S3BlobStore, Polly v8 Outage Fallback, Epoch-Fenced Cache & Isolated ParseWorker",
      context:
        "M7 hardens Hemou for enterprise self-hosted and cloud-portable deployments across AI providers, S3 object storage, richer file formats (Office XML, email, HTML, ZIP), prompt-injection guardrails, and bounded resource limits on 4.8 GB Docker hosts without introducing copyleft/AGPL dependencies.",
      decision:
        "Support config-only AI chat swapping (Ollama, AzureOpenAI, OpenAI, and fail-closed CopilotSdk bridge seam) without ever altering the active embedding model/dimensions. Reuse S3BlobStore with Apache-2.0 SeaweedFS (never AGPL MinIO). Wrap outbound AI calls in Polly v8 pipelines (HemouResiliencePipelines) and fall back to ACL-pre-filtered FTS-only search during embedding outages. Add IPromptGuardrail output checking, ingestion DeadLettered state after MaxJobRetries, and an epoch-fenced AclAwareRetrievalCache (default disabled; bumped pre-write and post-commit under one lock). Isolate document/ZIP parsing inside out-of-process Hemou.ParseWorker bounded by Windows Job Objects or Linux ulimit -d/-t/-f (explicitly avoiding RLIMIT_AS because CoreCLR GC reserves large virtual address space at startup). Keep .msg files at L0 because available .msg parsers pull MPL-2.0/MPL-1.1 transitives.",
      chosenImpact: {
        pros: [
          "Pathological or crashing DOCX/XLSX/ZIP parses kill only Hemou.ParseWorker, never taking down Hemou.Api.",
          "Epoch-fenced cache invalidation prevents stale pre-revocation reads from ever publishing post-revocation.",
          "Zero copyleft/AGPL risk while preserving .msg downloadability at L0."
        ],
        tradeoffs: [
          "Retrieval cache epoch is per-instance, so RetrievalCacheEnabled defaults to false and must stay off in multi-instance deployments.",
          ".msg Outlook containers are downloadable at L0 but not text-indexed without an approved exception."
        ],
        opsCost: "Spawns short-lived/pooled Hemou.ParseWorker processes; optional SeaweedFS container under --profile s3."
      },
      alternatives: [
        {
          name: "MinIO for S3 storage and MsgReader for .msg parsing",
          rejectedImpact: "MinIO is AGPL-3.0 and MsgReader pulls MPL-2.0/MPL-1.1 transitives (OpenMcdf/UTF.Unknown), violating Hemou's permissive-only policy."
        },
        {
          name: "In-process parsing or Linux RLIMIT_AS (ulimit -v) sandboxing",
          rejectedImpact: "In-process OOM/native crashes bring down Hemou.Api, while RLIMIT_AS prevents CoreCLR from booting due to virtual memory reservations."
        }
      ],
      reversibility: "Easy — providers, S3 vs LocalFS, caching, and worker limits are all config-driven.",
      codeRefs: [
        "docs/adr/0011-provider-portability-and-resilience.md",
        "src/Hemou.Infrastructure/Ai/AiServiceRegistration.cs",
        "src/Hemou.Infrastructure/Knowledge/Storage/S3BlobStore.cs",
        "src/Hemou.Infrastructure/Resilience/HemouResiliencePipelines.cs",
        "src/Hemou.Infrastructure/Caching/AclAwareRetrievalCache.cs",
        "src/Hemou.Infrastructure/Caching/CacheInvalidatingRetrievalProjectionWriter.cs",
        "src/Hemou.Infrastructure/Knowledge/Parsing/IsolatedParseWorkerClient.cs",
        "src/Hemou.ParseWorker/Program.cs"
      ]
    },
    {
      id: "ADR-0012",
      category: "Software Knowledge",
      milestone: "M8",
      title: "Separate SoftwareKnowledge Context, Bounded git CLI, Syntax-Only AST & Monotonic acl_version Guard",
      context:
        "Track B introduces Git repository ingestion, multi-language symbol extraction (C#, TypeScript, JavaScript, Python, Go), and immutable commit-pinned citations (repo/path:Lx-Ly@commit) under repository ACLs.",
      decision:
        "Model SoftwareKnowledge (software_knowledge.*) as a separate bounded context from Knowledge (knowledge.*), communicating with Retrieval via transactional outbox events (CodeUnitIndexedV1, CodeUnitRemovedV1, RepositoryAclChangedV1). Use a hardened bounded git CLI subprocess (GitRepositoryConnector: hooks/filters/submodules/LFS/credential-helpers/global-config disabled, bare {repositoryId:N}.git cache, remote.origin.url re-pinned each fetch, git cat-file --batch, partial-fetch + byte/time quotas) rather than LibGit2Sharp. Parse C# with syntax-only Roslyn and TS/JS/Python/Go with TreeSitter.DotNet 1.3.0 (MIT). Index into a dedicated code Retrieval profile (simple FTS config, independent embedding dimensions e.g. 768), store immutable commit snapshots under Hemou:CodeKnowledge:SnapshotRoot, and guard out-of-order outbox ACLs using monotonic acl_version tracked in retrieval.code_repository_acls.",
      chosenImpact: {
        pros: [
          "Untrusted repositories cannot execute Git hooks, smudge filters, or MSBuild targets.",
          "Identifier names survive indexing intact via PostgreSQL simple FTS config and trigram matching.",
          "ACL-only changes propagate across code tables, retrieval.chunks, and snapshots with 0 re-embeddings and cannot be rolled back by stale outbox retries."
        ],
        tradeoffs: [
          "Requires git CLI installed on the API/worker host (added to src/Hemou.Api/Dockerfile).",
          "Dedicated SnapshotRoot disk usage grows with tracked commit snapshots."
        ],
        opsCost: "Persistent writable volume (hemou_code_knowledge_data) for bare repos and immutable commit snapshots."
      },
      alternatives: [
        {
          name: "LibGit2Sharp native bindings",
          rejectedImpact: "Native libgit2 packaging friction and weaker control over modern partial-fetch filters and process deadlines."
        },
        {
          name: "Store code files inside Knowledge Document/RevisionGroup model",
          rejectedImpact: "Conflates Git commit-SHA incremental diffs and AST symbol tables with engineering drawing revision lifecycles."
        }
      ],
      reversibility: "Moderate — Git connector, AST parser registry, and snapshot store sit behind Application interfaces.",
      codeRefs: [
        "docs/adr/0012-track-b-software-knowledge-and-ast-indexing.md",
        "src/Hemou.Domain/SoftwareKnowledge/Repository.cs",
        "src/Hemou.Infrastructure/SoftwareKnowledge/Git/GitRepositoryConnector.cs",
        "src/Hemou.Infrastructure/SoftwareKnowledge/Parsing/RoslynCSharpAstParser.cs",
        "src/Hemou.Infrastructure/SoftwareKnowledge/Parsing/TreeSitterAstParser.cs",
        "src/Hemou.Infrastructure/Retrieval/CodeKnowledgeOutboxConsumer.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0014_software_knowledge_schema.sql",
        "src/Hemou.Infrastructure/Persistence/Migrations/0015_retrieval_source_identity_and_code_profile.sql"
      ]
    },
    {
      id: "ADR-0013",
      category: "API Contracts & Routing",
      milestone: "M9",
      title: "Pinned Contract Parsers, ImmutableSnapshotRefResolver, unknown != anonymous, api_specs & Deterministic Query Router",
      context:
        "Questions often span both API/event contracts (OpenAPI, AsyncAPI, Protobuf) and the code implementing them. M9 must safely parse untrusted specs without SSRF/local-file leaks or YAML alias bombs, represent undeclared auth honestly, and automatically route queries across docs, code, and api_specs.",
      decision:
        "Adopt pinned permissive parsers: Microsoft.OpenApi 2.13.1 + Microsoft.OpenApi.YamlReader (MIT), ByteBard.AsyncAPI.NET.Readers 4.0.0 (Apache-2.0), and protobuf-net.Reflection 3.4.51 (Apache-2.0, extern alias). Resolve all $ref/imports strictly in-memory via ImmutableSnapshotRefResolver (rejecting URIs, absolute/UNC paths, and symlinks) protected by YamlAliasExpansionGuard and MaxExpandedNodes/MaxSchemaDepth/timeout caps. Model EffectiveAuthRequirement so missing security is Unknown—never Anonymous (reserved for explicit security: []). Activate api_specs profile (simple FTS, 768-dim partial HNSW, monotonic tombstones in retrieval.api_contract_acls). Route queries via deterministic-first RuleAndLlmQueryRouter (EnableLlmClassification=false default), running ACL-pre-filtered per-profile branches and fusing solely by rank-only RRF (k=60).",
      chosenImpact: {
        pros: [
          "Zero SSRF, local-file disclosure, or billion-laughs DoS during contract parsing.",
          "Undeclared auth is never misreported to engineers or auditors as public/anonymous.",
          "Cross-profile fusion never compares incompatible raw cosine scores across 1024-dim and 768-dim models."
        ],
        tradeoffs: [
          "Deterministic routing rules may fall back to multi-profile search on unusual phrasing unless users pick explicit scope chips or enable LLM classification.",
          "Removed contracts retain small tombstone rows in retrieval.api_contract_acls to block out-of-order outbox resurrection."
        ],
        opsCost: "Adds third embedding index profile (api_specs); zero added LLM latency on the default deterministic routing path."
      },
      alternatives: [
        {
          name: "Treat omitted OpenAPI security as Anonymous",
          rejectedImpact: "Falsely classifies unannotated internal endpoints as publicly accessible."
        },
        {
          name: "LLM-first query router and cross-profile score normalization",
          rejectedImpact: "Adds >2s CPU latency per chat turn and mixes uncalibrated similarity scales across distinct embedding spaces."
        }
      ],
      reversibility: "Easy — router strategy, profile list, and parser options are isolated behind IQueryRouter and config.",
      codeRefs: [
        "docs/adr/0013-api-contract-indexing-and-query-routing.md",
        "src/Hemou.Domain/SoftwareKnowledge/EffectiveAuthRequirement.cs",
        "src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/ImmutableSnapshotRefResolver.cs",
        "src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/YamlAliasExpansionGuard.cs",
        "src/Hemou.Infrastructure/Retrieval/RuleAndLlmQueryRouter.cs",
        "src/Hemou.Infrastructure/Retrieval/ApiContractsOutboxConsumer.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0016_api_contracts_schema.sql",
        "src/Hemou.Infrastructure/Persistence/Migrations/0017_retrieval_api_specs_profile.sql"
      ]
    },
    {
      id: "ADR-0014",
      category: "Service Graph & GraphRAG",
      milestone: "M10",
      title: "PostgreSQL WITH RECURSIVE Service Graph, RepositoryGraphSlice, Per-Hop SQL ACLs & Single-Seed GraphRAG",
      context:
        "Answering multi-hop impact questions ('Which services break if I change the OrderPlaced event schema?') requires a cross-repository service dependency graph with strict per-hop ACL enforcement, bounded traversal, and honest static-analysis framing.",
      decision:
        "Store canonical identities (service_nodes), repository-owned assertions (node_assertions), edges (graph_edges), and slices (graph_slices) in plain PostgreSQL tables (0018/0019) and traverse via bounded Dapper WITH RECURSIVE queries (no Apache AGE or Neo4j). Use RepositoryGraphSlice as the per-repository write aggregate rebuilt under pg_advisory_xact_lock with monotonic acl_version and tombstones. Enforce ACLs at the start node AND every recursive hop (edge ACL + live repository ACL + visible target node assertion) so hidden intermediates terminate traversal with zero transitive existence leak. In GraphRagExpander (isolated behind IServiceGraphReadService), expand only a single unambiguous authorized seed, fuse up to MaxExpandedChunks in rank-only RRF, frame answers as 'potentially affected services within the indexed snapshot visible to you', wrap graph summaries in nonce-delimited untrusted blocks, and lazy-load Cytoscape.js (MIT) in Angular.",
      chosenImpact: {
        pros: [
          "Works on any managed PostgreSQL without extension lock-in (unlike Apache AGE) and keeps ACL joins inside the recursive step.",
          "Zero existence leak of hidden intermediate services via paths, counts, or truncation flags.",
          "Per-repository write boundaries eliminate lock contention on shared canonical nodes."
        ],
        tradeoffs: [
          "Orphan service_nodes rows accumulate if all repository assertions are removed (invisible to callers, reused if re-added).",
          "Ambiguous seed terms fall back to standard hybrid retrieval rather than guessing."
        ],
        opsCost: "Zero extra database containers; traversal bounded by MaxTraversalDepth (4), MaxExpandedNodes (200), MaxExpandedEdges (500), and QueryTimeoutSeconds (2)."
      },
      alternatives: [
        {
          name: "Apache AGE or Neo4j external graph database",
          rejectedImpact: "AGE is unavailable on several managed Postgres offerings and Neo4j adds a second datastore, ACL sync lag, and licensing overhead."
        },
        {
          name: "Filter ACLs only on the final traversal result set",
          rejectedImpact: "Allows callers to infer the existence of hidden intermediate services from downstream reachability."
        }
      ],
      reversibility: "Moderate — storage and traversal sit behind IServiceGraphRepository and IServiceGraphReadService.",
      codeRefs: [
        "docs/adr/0014-postgres-service-graph-and-graphrag.md",
        "src/Hemou.Domain/SoftwareKnowledge/Graph/RepositoryGraphSlice.cs",
        "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/DapperServiceGraphRepository.cs",
        "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/PostgresServiceGraphReadService.cs",
        "src/Hemou.Infrastructure/Retrieval/GraphRagExpander.cs",
        "src/Hemou.Infrastructure/Retrieval/CompositeCitationAclVerifier.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0018_service_graph_schema.sql",
        "src/Hemou.Infrastructure/Persistence/Migrations/0019_service_graph_traversal_and_slices.sql"
      ]
    },
    {
      id: "ADR-0015",
      category: "Production & Compliance",
      milestone: "M11",
      title: "Single-VM Compose + Managed PG Parity, Non-Root Caddy, Fail-Fast Preflight, Permissive Ops & DSR Audit Reconciliation",
      context:
        "M11 readies Hemou for v1.0.0 production deployment (single-tenant on-prem VM with managed PostgreSQL PITR and off-host S3), TLS/container hardening, permissive observability and load testing, and GDPR Data Subject Requests reconciled with the immutable audit hash chain.",
      decision:
        "Deploy via shared docker-compose.yml with local/prod overlays using identical images. Put non-root Caddy (derived hemou/caddy image stripping cap_net_bind_service xattr so cap_drop: [ALL] + no-new-privileges works on ports 8080/8443) in front for TLS 1.2/1.3 + HSTS. Run ProductionConfigStartupValidator, DatabasePreflightChecker, and DbUp PreMigrationBackupGate fail-fast on startup. Bundle permissive observability (OTel Collector, Prometheus, Alertmanager, Pushgateway, Aspire Dashboard/Perses — never AGPL Grafana) and Apache JMeter load tests (never AGPL k6 or commercial NBomber). Reconcile GDPR DSR deletion via DataSubjectRequest + UserDataDeletionRequestedV1 outbox: delete user conversations/non-evidential rows, pseudonymize retained workflow actors, redact PII metadata/chunks under Decision X1, retain blobs per policy, and delete subject audit_payloads while appending an \"AuditPayloadTombstoned\" entry in AuditDsrDeletionOutboxConsumer so VerifyAuditChain stays valid.",
      chosenImpact: {
        pros: [
          "GDPR Art. 17 erasure and cryptographic audit chain verification coexist without breaking append-only triggers.",
          "Misconfigured production deployments (HTTP OIDC, weak DB SSL, missing backup marker, dev gates) fail fast before serving traffic.",
          "100% permissive observability and load-testing stack."
        ],
        tradeoffs: [
          "Single app VM remains a documented single point of failure (2h RTO via VM reprovisioning; PITR RPO <= 15 min).",
          "In-memory SSE replay buffer and tool rate limiter remain single-instance until externalized."
        ],
        opsCost: "Managed PostgreSQL + off-host S3 + single hardened VM running Caddy, API, Web, and permissive observability stack."
      },
      alternatives: [
        {
          name: "Hard-delete audit_entries rows on DSR erasure",
          rejectedImpact: "Violates append-only audit triggers and permanently breaks SHA-256 hash-chain verification."
        },
        {
          name: "Bundle Grafana, k6, or NBomber",
          rejectedImpact: "Grafana and k6 are AGPL-3.0 and NBomber is commercial, violating Hemou's permissive-only licensing rule."
        }
      ],
      reversibility: "Moderate — Compose overlays can migrate to multi-VM/Kubernetes once single-instance state (X-09) is externalized.",
      codeRefs: [
        "docs/adr/0015-production-readiness-and-compliance.md",
        "docker/caddy/Dockerfile",
        "docker-compose.prod.yml",
        "src/Hemou.Infrastructure/Deployment/ProductionConfigStartupValidator.cs",
        "src/Hemou.Infrastructure/Persistence/PreMigrationBackupGate.cs",
        "src/Hemou.Infrastructure/Audit/AuditDsrDeletionOutboxConsumer.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0020_data_subject_requests.sql"
      ]
    },
    {
      id: "ADR-0016",
      category: "External AI & Egress",
      milestone: "M12",
      title: "Source DataClassification, Reference-Only Secrets, Per-Stage Routing, Pre-Egress PII Redaction & SSRF Hardening",
      context:
        "Organizations deploying Hemou need to route ingestion stages (Embedding, Extraction, OCR) per index profile to external API-key providers (OpenAI, Azure OpenAI, remote Ollama, external HTTP OCR) while keeping local Ollama as the offline default, preventing Confidential/Restricted leakage, storing zero plaintext keys, and defending against SSRF/DNS-rebinding.",
      decision:
        "Add DataClassification (Public, Internal, Confidential, Restricted; default Internal) and allow_external_ai_egress (default false) to admin_sources; permit external egress only when opted-in AND Public/Internal. Resolve secrets exclusively from env:NAME or file:NAME via ISecretResolver into RedactedSecret (migration 0021 clears legacy non-reference secret_ref values). Route ingestion stages via IngestionAiProviderRouter with VerifiedLocalAiProviderPolicy, dimension-mismatch guards (never cross-dimension fallback), always-on ExternalEgressPiiRedactor (refusing binary external OCR when pre-redaction is required), and durable pre-egress Allowed audit records before external HTTP calls. Enforce SSRF/DNS-rebinding protection via ExternalEndpointValidator + SocketsHttpHandler.ConnectCallback (HemouExternalAi client, AllowAutoRedirect=false), plus final M12 hardening commits (0386405 routing permitted global external ingestion through SSRF-protected client, 24c9149 BoundedResponseReader/BoundedHttpContent/ExternalAiGuardHandler body bounds, and 0cedd35 SanitizingOllamaClient scrubbing OllamaException/HttpRequestException errors).",
      chosenImpact: {
        pros: [
          "Zero plaintext API keys in PostgreSQL, ProblemDetails, logs, OTel traces, or outbox audit events.",
          "Verified-local defaults keep air-gapped Ollama/Tesseract workflows unaffected while chat/RAG stays untouched.",
          "Connect-time IP validation, non-redirecting transport, bounded stream reads, and upstream error sanitization close SSRF, chunked-OOM, and key-echo vectors."
        ],
        tradeoffs: [
          "External OCR requires administrators to explicitly disable pii_redaction_before_external on the source because raw page images cannot be text-redacted.",
          "Switching a profile's embedding provider to different dimensions requires re-indexing."
        ],
        opsCost: "Per-provider Polly v8 pipeline cache keyed by config fingerprint; operators supply API keys via env vars or secret files."
      },
      alternatives: [
        {
          name: "Encrypt plaintext API keys in PostgreSQL via ASP.NET DataProtection",
          rejectedImpact: "Introduces key-ring custody and rotation complexity; env:/file: references fit single-VM and container secret mounts cleanly."
        },
        {
          name: "WireMock.Net for external AI security tests",
          rejectedImpact: "Expands transitive NuGet dependency/license surface; in-process WebApplication loopback servers and fake HttpMessageHandlers cover SSRF/DNS-rebinding tests with zero new packages."
        }
      ],
      reversibility: "Easy — per-stage bindings, source egress flags, and VerifiedLocalAiProviderPolicy are database/config controlled.",
      codeRefs: [
        "docs/adr/0016-external-ai-ingestion-providers-and-egress-policy.md",
        "src/Hemou.Application/Security/ExternalAiEgressPolicy.cs",
        "src/Hemou.Infrastructure/Security/SecretReferenceResolver.cs",
        "src/Hemou.Infrastructure/Ai/IngestionAiProviderRouter.cs",
        "src/Hemou.Infrastructure/Security/ExternalEgressPiiRedactor.cs",
        "src/Hemou.Infrastructure/Security/ExternalEndpointValidator.cs",
        "src/Hemou.Infrastructure/Security/ExternalAiHttpClientFactory.cs",
        "src/Hemou.Infrastructure/Security/BoundedResponseReader.cs",
        "src/Hemou.Infrastructure/Security/BoundedHttpContent.cs",
        "src/Hemou.Infrastructure/Ai/SanitizingOllamaClient.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0021_external_ai_ingestion_providers.sql"
      ]
    }
  ],

  crossCutting: [
    {
      id: "X-01",
      category: "Cross-Cutting",
      milestone: "M1–M11",
      title: "Decision X1 Same-UoW Knowledge<->Retrieval (IDbSession) vs. Outbox Eventual Consistency",
      context:
        "Knowledge owns Document, RevisionGroup, ReviewItem, and ACL overrides (knowledge.*), while Retrieval owns ChunkProjection and DocumentMetadataProjection (retrieval.*) with zero cross-context SQL joins. When a document is ingested, reprocessed, superseded, human-corrected, ACL-overridden, or DSR-redacted, search results must reflect the mutation immediately without stale-ACL leaks.",
      decision:
        "Use Decision X1 (same-UoW synchronous Application contract) for Knowledge <-> Retrieval consistency: Knowledge Application handlers invoke IRetrievalProjectionWriter / IRetrievalDsrRedactor inside the same EfCoreUnitOfWork + IDbSession NpgsqlTransaction so EF Core writes and Dapper projection writes commit or roll back atomically. Reserve the M6 transactional outbox (OutboxUnitOfWorkDecorator) for asynchronous cross-context consumers where eventual consistency is desired (Audit, Evaluation, Track B SoftwareKnowledge -> Retrieval, and GDPR DSR fan-out).",
      chosenImpact: {
        pros: [
          "Zero window where Knowledge ACLs/revisions disagree with Retrieval search projections.",
          "Rollback of either side leaves both schemas untouched without compensating saga code.",
          "Strict schema isolation preserved (Knowledge never queries retrieval.*, Retrieval never joins knowledge.*)."
        ],
        tradeoffs: [
          "Ingestion and review-decision transactions stay open slightly longer while writing Retrieval chunk/metadata projections (mitigated by embedding in memory before opening locks/writes).",
          "Requires explicit IDbSession transaction attachment across EF Core and Dapper."
        ],
        opsCost: "Zero extra infrastructure; shares a single PostgreSQL connection/transaction per command scope."
      },
      alternatives: [
        {
          name: "Transactional outbox for Knowledge -> Retrieval chunk/ACL sync",
          rejectedImpact: "Introduces async lag between review/ACL/revision commits and search visibility, risking temporary stale-revision or revoked-ACL search hits."
        },
        {
          name: "Cross-schema SQL foreign keys and JOINs between retrieval.chunks and knowledge.documents",
          rejectedImpact: "Breaks bounded-context isolation enforced by BoundedContextIsolationTests and prevents independent Retrieval projection tuning."
        }
      ],
      reversibility: "Moderate — IRetrievalProjectionWriter is already an Application contract, so its implementation could dispatch asynchronously later if eventual consistency became acceptable.",
      codeRefs: [
        "docs/domain-model.md",
        "src/Hemou.Infrastructure/Persistence/DbSession.cs",
        "src/Hemou.Infrastructure/Persistence/EfCoreUnitOfWork.cs",
        "src/Hemou.Application/Retrieval/Contracts/IRetrievalProjectionWriter.cs",
        "src/Hemou.Infrastructure/Retrieval/PostgresRetrievalProjectionWriter.cs",
        "src/Hemou.Infrastructure/Outbox/OutboxUnitOfWorkDecorator.cs"
      ]
    },
    {
      id: "X-02",
      category: "Cross-Cutting",
      milestone: "M1–M12",
      title: "Permissive-Only Licensing Policy & Every Replaced Component",
      context:
        "Hemou targets enterprise adoption and clean portfolio licensing, requiring every bundled runtime library, parser, CI scanner, load tester, and service container to use permissive OSS licenses (MIT, Apache-2.0, BSD, MS-PL, PostgreSQL, ISC, BlueOak-1.0.0, CC0/CC-BY).",
      decision:
        "Enforce a strict permissive-only dependency gate across NuGet, npm, Docker images, and CI tooling, explicitly excluding AGPL, GPL/LGPL-linked libraries, MPL parsers, and commercial EULAs. Replace every flagged component: MediatR v13+ (commercial) -> Mediator.SourceGenerator 3.0.2 (MIT); MinIO (AGPL-3.0) -> SeaweedFS (Apache-2.0) via AWSSDK.S3; Grafana (AGPL-3.0) -> Aspire Dashboard (MIT) / Perses (Apache-2.0) + Prometheus/Alertmanager (Apache-2.0); k6 (AGPL-3.0) & NBomber (commercial) -> Apache JMeter (Apache-2.0); gitleaks-action@v2 (commercial EULA) -> pinned MIT gitleaks CLI v8.30.1 with SHA-256 checksum; JsonSchema.Net (OSMFEULA transitives) -> pure-BCL System.Text.Json validator; MsgReader (OpenMcdf MPL-2.0 / UTF.Unknown MPL-1.1) -> .msg kept safely at L0; WireMock.Net -> in-process WebApplication loopback servers.",
      chosenImpact: {
        pros: [
          "Zero copyleft, AGPL, or commercial license obligations across the entire shipped stack.",
          "Audited and documented in docs/plans/m007-license-scan.md and CI checks (dotnet list --vulnerable, npm audit)."
        ],
        tradeoffs: [
          "Outlook .msg attachments are stored and downloadable at L0 rather than text-parsed unless an explicit license exception is approved.",
          "Operators wanting Grafana dashboards connect their own external instance to Hemou's Prometheus."
        ],
        opsCost: "Periodic manual/CI checksum & license verification on dependency bumps (e.g., gitleaks tarball SHA-256)."
      },
      alternatives: [
        {
          name: "Allow AGPL containers (MinIO, Grafana, k6) and commercial/MPL libraries",
          rejectedImpact: "Introduces enterprise legal review blockers and copyleft/commercial compliance friction."
        }
      ],
      reversibility: "Easy per component — all replacements sit behind standard S3, OTLP/Prometheus, JMX, or internal C# port interfaces.",
      codeRefs: [
        "docs/plans/m007-license-scan.md",
        "docs/plans/assumptions-register.md",
        ".github/workflows/ci.yml",
        "src/Hemou.Infrastructure/Workflow/JsonSchemaToolArgumentValidator.cs",
        "src/Hemou.Infrastructure/Knowledge/Storage/S3BlobStore.cs",
        "tests/Hemou.LoadTests/mixed-500-users.jmx"
      ]
    },
    {
      id: "X-03",
      category: "Cross-Cutting",
      milestone: "M1–M11",
      title: "404 Not Found vs. 403 Forbidden Existence-Leak Prevention Policy",
      context:
        "In a multi-principal knowledge base, returning 403 Forbidden for an existing document, conversation, approval, code file, contract, or graph node whose ACL excludes the caller reveals that the resource ID exists—an existence side-channel.",
      decision:
        "Enforce a crisp 401 -> 403 -> 404 authorization decision hierarchy: missing/invalid JWT returns 401 Unauthorized; failing an endpoint RBAC policy (e.g. non-Admin calling /api/admin/* or /api/audit/*, non-Approver calling /api/approvals/*, non-DocumentController calling /api/review/*) returns 403 Forbidden; passing RBAC but failing resource-level ACL/ownership checks on content reads (documents, chunks, previews, downloads, review items, conversations, approvals, workflow runs, code units/snapshots, API contracts, graph nodes/edges) returns 404 Not Found—even for Admin without an explicit ACL grant. Collection endpoints return 200 OK filtered to authorized items.",
      chosenImpact: {
        pros: [
          "Prevents ID probing and existence inference across every content surface, including Track B code/contract/graph endpoints.",
          "Preserves clear 403 diagnostics when a user lacks the coarse role capability for an entire feature area."
        ],
        tradeoffs: [
          "Debugging legitimate ACL misconfigurations requires inspecting audit/admin logs rather than relying on HTTP 403 from content endpoints."
        ],
        opsCost: "Zero runtime overhead; enforced uniformly via SQL principal-overlap predicates and Application ACL checkers."
      },
      alternatives: [
        {
          name: "Return 403 Forbidden on ACL-denied document/graph reads",
          rejectedImpact: "Leaks whether confidential document UUIDs, repository contracts, or hidden graph services exist."
        }
      ],
      reversibility: "Easy in endpoint mappers, though permanently undesirable for content-ACL surfaces due to security invariants.",
      codeRefs: [
        "docs/security.md",
        "src/Hemou.Api/Endpoints/KnowledgeEndpoints.cs",
        "src/Hemou.Api/Endpoints/GraphEndpoints.cs",
        "src/Hemou.Api/Endpoints/ApiContractEndpoints.cs",
        "src/Hemou.Api/Endpoints/ApprovalEndpoints.cs",
        "tests/Hemou.Security.Tests/ZeroLeakAndToolSecurityTests.cs"
      ]
    },
    {
      id: "X-04",
      category: "Cross-Cutting",
      milestone: "M3, M8, M9, M12",
      title: "1024-dim docs vs. 768-dim code/api_specs Partial HNSW Indexes & Dimension Isolation",
      context:
        "General engineering documents use qwen3-embedding:0.6b (1024 dimensions) while code and API contract profiles use code-specialized models (such as nomic-embed-text at 768 dimensions). Storing all chunks in retrieval.chunks with an untyped pgvector column requires preventing HNSW cast errors and mixed-space cosine comparisons.",
      decision:
        "Keep retrieval.chunks.embedding untyped so multiple profiles coexist in one table, and define separate partial expression HNSW indexes per profile and dimension: ix_retrieval_chunks_docs_hnsw (WHERE index_profile = 'docs' AND vector_dims(embedding) = 1024) and 768-dim partial HNSW indexes for code (0015) and api_specs (0017). Enforce strict per-profile dimension matching on both indexing and query (BatchEmbeddingService / EmbeddingDimensionMismatchException), disallow cross-dimension fallback in M12, and fuse multi-profile query results strictly by rank-only RRF (k=60).",
      chosenImpact: {
        pros: [
          "Each domain uses an optimal embedding model/dimension without schema proliferation across separate chunk tables.",
          "Partial predicates prevent expression-cast errors from differently sized vectors and keep HNSW indexes lean.",
          "Swap of chat LLM never invalidates existing vector indexes."
        ],
        tradeoffs: [
          "Changing an index profile's embedding dimensions requires a new migration/index predicate and full profile re-indexing.",
          "M12 external embedding providers cannot fall back to a local model of a different dimension."
        ],
        opsCost: "One partial HNSW index per active profile in PostgreSQL; multiple embedding models loaded if multiple profiles run concurrently."
      },
      alternatives: [
        {
          name: "Force a single global 1024-dim embedding model for docs, code, and contracts",
          rejectedImpact: "Sacrifices code/API retrieval quality when specialized 768-dim models outperform general prose embeddings."
        },
        {
          name: "Separate chunks_docs, chunks_code, chunks_api tables",
          rejectedImpact: "Duplicates ACL, FTS, and projection-writer infrastructure across three identical schemas."
        }
      ],
      reversibility: "Moderate — isolated to Retrieval migrations and IndexProfile configuration.",
      codeRefs: [
        "src/Hemou.Infrastructure/Persistence/Migrations/0006_hybrid_retrieval_and_conversations.sql",
        "src/Hemou.Infrastructure/Persistence/Migrations/0015_retrieval_source_identity_and_code_profile.sql",
        "src/Hemou.Infrastructure/Persistence/Migrations/0017_retrieval_api_specs_profile.sql",
        "src/Hemou.Infrastructure/Retrieval/PostgresHybridSearchReadStore.cs",
        "src/Hemou.Infrastructure/Retrieval/EmbeddingDimensionMismatchException.cs",
        "src/Hemou.Infrastructure/Retrieval/RuleAndLlmQueryRouter.cs"
      ]
    },
    {
      id: "X-05",
      category: "Cross-Cutting",
      milestone: "M3, M4, M7, M10",
      title: "Nonce-Tagged <untrusted_source nonce=\"...\"> Delimiters, Static-Only System Prompts & IPromptGuardrail",
      context:
        "Retrieved document chunks, enterprise tool outputs, and repository-controlled service graph node/edge names can contain adversarial prompt-injection text attempting to hijack instructions, close XML delimiters, or leak secrets.",
      decision:
        "Keep system prompts strictly static (never interpolate document text, tool output, or repo-controlled GraphRAG seed/node names into the system prompt). Wrap all untrusted evidence—retrieved chunks, tool responses (IsUntrusted=true), and M10 service_graph_impact blocks—inside per-call cryptographic nonce-tagged <untrusted_source nonce=\"...\"> delimiters via RagPromptBuilder, neutralizing '<' and any occurrences of the nonce inside untrusted text. Validate model output before streaming to clients using IPromptGuardrail (InputOutputPromptGuardrail) via OutputGuardrailAsyncEnumerator.",
      chosenImpact: {
        pros: [
          "Prevents injected documents or tool payloads from breaking out of evidence tags with static closing tags.",
          "Repository-controlled GraphRAG names never enter trusted system instruction space.",
          "Verified against red-team suites in PromptInjectionRedTeamTests."
        ],
        tradeoffs: [
          "Delimiter tokens and static framing consume a small slice of the 4096-token context window.",
          "Angle-bracket neutralization slightly alters literal XML/HTML snippets inside prompts (citations still link to raw chunks/snapshots)."
        ],
        opsCost: "Negligible CPU cost in RagPromptBuilder and InputOutputPromptGuardrail."
      },
      alternatives: [
        {
          name: "Static XML delimiters (<context>...</context>) without nonce or escaping",
          rejectedImpact: "Trivially bypassed by any document containing '</context>' followed by injected instructions."
        },
        {
          name: "Interpolate GraphRAG seed and affected service summary into system prompt",
          rejectedImpact: "Allows malicious repository manifests or OpenAPI titles to inject directly into system instructions."
        }
      ],
      reversibility: "Easy — contained in RagPromptBuilder, StreamChatReplyHandler, and IPromptGuardrail.",
      codeRefs: [
        "src/Hemou.Application/Conversation/RagPromptBuilder.cs",
        "src/Hemou.Application/Conversation/StreamChatReplyHandler.cs",
        "src/Hemou.Application/Conversation/IPromptGuardrail.cs",
        "src/Hemou.Infrastructure/Security/InputOutputPromptGuardrail.cs",
        "tests/Hemou.Security.Tests/PromptInjectionRedTeamTests.cs"
      ]
    },
    {
      id: "X-06",
      category: "Cross-Cutting",
      milestone: "M2, M7, M10",
      title: "Offline-First Angular Assets (pdf.worker.min.mjs, Lazy cytoscape, Zero CDN)",
      context:
        "Hemou targets air-gapped and offline enterprise deployments (NFR-PORT-1). Any runtime fetch to unpkg, jsdelivr, Google Fonts, or external CDNs breaks in isolated networks and leaks client telemetry.",
      decision:
        "Bundle all frontend dependencies locally inside the Angular build with zero external CDN links: configure angular.json to copy pdf.worker.min.mjs from node_modules/pdfjs-dist/build into /assets, bundle marked, dompurify, and angular-auth-oidc-client locally, and lazy-load cytoscape (^3.35.0, MIT) exclusively inside the lazy-loaded /impact feature route (ImpactExplorerComponent + impact-graph-renderer.ts) so the initial bundle stays small.",
      chosenImpact: {
        pros: [
          "100% functional in air-gapped networks and under strict CSP directives.",
          "Cytoscape (~300+ KB) never bloats initial chat/library bundle load times."
        ],
        tradeoffs: [
          "Built web assets include the local PDF.js worker and lazy graph chunk inside the Nginx/Caddy static image."
        ],
        opsCost: "Zero external CDN dependencies; served from the single non-root web container."
      },
      alternatives: [
        {
          name: "Load pdf.worker.min.mjs or Cytoscape from a public CDN",
          rejectedImpact: "Fails completely in offline/air-gapped deployments and violates NFR-PORT-1 and strict CSP rules."
        },
        {
          name: "Eagerly import Cytoscape in the root bundle",
          rejectedImpact: "Pushes initial Angular bundle size toward the 500 kB warning / 1 MB error budget for users who only open Chat."
        }
      ],
      reversibility: "Easy — controlled via angular.json assets and Angular standalone lazy routes.",
      codeRefs: [
        "web/angular.json",
        "web/package.json",
        "web/src/app/app.routes.ts",
        "web/src/app/features/graph/impact-explorer.component.ts",
        "web/src/app/features/graph/impact-graph-renderer.ts"
      ]
    },
    {
      id: "X-07",
      category: "Cross-Cutting",
      milestone: "M3, M6, M7, M9, M11",
      title: "Honest Benchmarking & Unmeasured/Diagnostic Evaluation Policy",
      context:
        "CPU-only CI and 4.8 GB reference VMs cannot honestly run 500-user concurrency or live LLM-as-judge suites on every PR without flaking or tempting teams to extrapolate unmeasured numbers as verified SLO passes.",
      decision:
        "Enforce strict measurement honesty across evaluation and benchmarks: MetricOutcome separates Passed, Failed, Unmeasured, and Diagnostic, and MetricValue forbids reporting Unmeasured as Passed. Deterministic CI eval-smoke uses frozen embeddings (eval/fixtures/frozen-embeddings.json) and marks LLM metrics Unmeasured; llama3.2:3b judge scores are labeled Diagnostic. Benchmarks explicitly report synthetic/fake-embedding scope and hardware misses: M3/M7 ONNX reranker benchmark used fake ICrossEncoderScorer; M7 100k-chunk benchmark honestly recorded concurrency-4 DB-only p95 (520 ms vs <500 ms target) and CPU ingestion (36.7 pages/min vs >=50 target) as misses; M9 router benchmark (386.6 ms p95 over 9k chunks) disclosed fake embeddings; M11 JMeter benchmark disclosed 1-vCPU/4.8 GB 100-thread ceiling, catalog-only search.jmx, and estimated vs measured 500-user production sizing.",
      chosenImpact: {
        pros: [
          "Stakeholders and operators never mistake CI smoke runs or fake-embedding tests for production GPU/500-user load verification.",
          "Fast, deterministic PR eval-smoke gate runs in CI with zero Ollama dependency."
        ],
        tradeoffs: [
          "True 500-user SLOs and >=50 pages/min ingestion require documented staging/production hardware runs before sign-off."
        ],
        opsCost: "No GPU/large-cluster CI runner needed; JMeter plans (.jmx) are ready for staging runs."
      },
      alternatives: [
        {
          name: "Extrapolate 100-thread / fake-embedding metrics to claim 500-user SLO compliance",
          rejectedImpact: "Hides real CPU embedding bottlenecks and misleads capacity planning."
        }
      ],
      reversibility: "Easy — Full evaluation mode and production JMeter runs populate real measurements without schema changes.",
      codeRefs: [
        "src/Hemou.Domain/Evaluation/MetricOutcome.cs",
        "src/Hemou.Domain/Evaluation/MetricValue.cs",
        "docs/plans/m007-benchmark-report.md",
        "docs/benchmarks/m9-router-benchmark.md",
        "docs/capacity-and-sizing.md",
        "docs/evaluation-report.md",
        "eval/golden-dataset.json"
      ]
    },
    {
      id: "X-08",
      category: "Cross-Cutting",
      milestone: "M4, M5, M6, M10",
      title: "Spec Deviations Documented & Justified (M4 LA-1/LA-2, M5, M6 head+1, M10)",
      context:
        "As milestones stacked sequentially from M1 to M12, several original milestone spec tables contained illustrative route names, sequence mechanisms, or aggregate names that conflicted with existing contracts, transactional integrity, or concurrency boundaries.",
      decision:
        "Permit deliberate spec deviations only when justified by correctness, backward compatibility, or concurrency safety, and record every deviation visibly in docs/assumptions-and-decisions.md and ADRs: (1) M4 LA-1/LA-2 kept real M1/M2 routes (/api/review/items, bulk /api/knowledge/documents/reprocess) and returned revision history inside GET /api/knowledge/documents/{id} rather than adding a redundant /revisions endpoint; (2) M5 added NuGet/EF/boundary/tool-catalog refinements (documented in M5-D1–M5-D6); (3) M6 replaced BIGSERIAL with advisory-locked head + 1 for audit.audit_entries.sequence_number to eliminate rollback gaps; (4) M10 implemented RepositoryGraphSlice + DapperServiceGraphRepository + GraphProvenance + shared Hemou:CodeKnowledge:Graph caps (no redundant ServiceGraphUpdated event) instead of a contended shared ServiceNode EF aggregate.",
      chosenImpact: {
        pros: [
          "Prevents breaking existing APIs, introducing rollback gaps in audit chains, or creating EF contention on shared graph nodes.",
          "Independent auditors can trace every spec-to-implementation difference against recorded rationale."
        ],
        tradeoffs: [
          "Readers comparing old milestone specs verbatim to code must consult docs/assumptions-and-decisions.md and ADRs for the reconciled names."
        ],
        opsCost: "Documentation discipline only; zero runtime cost."
      },
      alternatives: [
        {
          name: "Follow initial spec drafts literally regardless of bugs or breaking churn",
          rejectedImpact: "Would have broken existing M1/M2 Angular routes, left BIGSERIAL gaps in the audit chain, and caused EF write contention on shared service nodes."
        }
      ],
      reversibility: "Documented per item — most deviations (head+1, RepositoryGraphSlice, single-sourced caps) are permanent improvements.",
      codeRefs: [
        "docs/assumptions-and-decisions.md",
        "docs/adr/0010-transactional-outbox-and-hash-chained-audit.md",
        "docs/adr/0014-postgres-service-graph-and-graphrag.md",
        "src/Hemou.Infrastructure/Audit/AuditOutboxConsumer.cs",
        "src/Hemou.Domain/SoftwareKnowledge/Graph/RepositoryGraphSlice.cs"
      ]
    },
    {
      id: "X-09",
      category: "Cross-Cutting",
      milestone: "M4, M5, M7, M11",
      title: "Single-Instance State Trade-Offs (Exact Components to Externalize Before Horizontal Scaling)",
      context:
        "Hemou v1.0.0 targets a single application VM running one Hemou.Api instance (ADR-0015). Several components intentionally use fast in-process memory structures rather than introducing Redis in v1.0.0, which creates explicit invariants that must be addressed before scaling out to multiple API replicas.",
      decision:
        "Document and bound all single-instance in-memory state explicitly: (1) InMemoryApprovalEventBroadcaster (M5-A6): 256-event Last-Event-ID SSE replay buffer in memory (must move to Postgres LISTEN/NOTIFY or Redis Pub/Sub); (2) SlidingWindowUserToolRateLimiter (LA-14) and API SecurityRateLimitingServiceRegistration: per-instance sliding windows keyed by sub/IP (must move to Redis distributed rate-limit store); (3) AclAwareRetrievalCache (ADR-0011): per-instance cache epoch (RetrievalCacheEnabled defaults to false and MUST stay false across multi-instance deployments until backed by shared invalidation); (4) ExternalProviderPipelineCache (ADR-0016): per-instance Polly v8 rate-limiter/breaker state; (5) Hemou.MockInternalApi SQLite store (M5-A2): single-node demo double only.",
      chosenImpact: {
        pros: [
          "Avoids running and securing a Redis cluster for single-VM on-prem v1.0.0 deployments.",
          "Clear, auditable checklist of the exact seams to swap when scaling horizontally."
        ],
        tradeoffs: [
          "Running >1 Hemou.Api replica without externalizing these 3 core seams (SSE broadcaster, rate limiters, retrieval cache) causes missed SSE events, multiplied rate limits, and stale cached ACLs."
        ],
        opsCost: "Saves a Redis container in v1.0.0; retrieval cache stays off by default as a safety guard."
      },
      alternatives: [
        {
          name: "Mandate Redis from M4 onward",
          rejectedImpact: "Adds operational overhead, TLS/auth config, and memory footprint inside the 4.8 GB local budget for a single-VM target."
        }
      ],
      reversibility: "Easy — every in-memory component sits behind an explicit interface (IApprovalEventBroadcaster, IUserToolRateLimiter, IRetrievalCache).",
      codeRefs: [
        "src/Hemou.Infrastructure/Workflow/InMemoryApprovalEventBroadcaster.cs",
        "src/Hemou.Infrastructure/Workflow/SlidingWindowUserToolRateLimiter.cs",
        "src/Hemou.Api/Middleware/SecurityRateLimitingServiceRegistration.cs",
        "src/Hemou.Infrastructure/Caching/AclAwareRetrievalCache.cs",
        "src/Hemou.Infrastructure/Ai/ExternalProviderPipelineCache.cs",
        "docs/adr/0015-production-readiness-and-compliance.md"
      ]
    },
    {
      id: "X-10",
      category: "Cross-Cutting",
      milestone: "M1–M12",
      title: "3-Tier Delivery & Audit Governance Model",
      context:
        "Delivering 12 milestones (83+ commits, 21 migrations through M12 / 25 as of v1.1.2, 16 ADRs) with AI coding agents risked context saturation, 15x Opus premium exhaustion (observed Nov 30 HTTP 402 stall), redundant Testcontainers re-runs on 4.8 GB CPU Docker, and unverified test claims.",
      decision:
        "Establish a 3-tier governance architecture documented in docs/plans/delivery-plan.md, docs/plans/credit-timing-audit.md, and docs/plans/assumptions-register.md (in-repo A-01–A-14, tracked as P-01–P-14 alongside Coordinator session extensions P-15–P-20 across M2–M12): (1) Coordinator (1x model, event-driven notify_on_idle, 85% budget guard, M(n+1) prep digests during M(n) audit, plan-review gate); (2) Milestone Lead (Claude Opus 5.5 15x, strictly <=4 turns and <=30 tool calls/milestone, reviews only high-risk Domain/migration/authz/contract diffs while delegating mechanical diff checks to a 1x code-review subagent, never re-runs tests on SHA-pinned fast-forwards); (3) Coding Worker (1x model, 3–5 commit phase batches, self-verification gate before reporting once per phase); and Independent Read-Only Auditor (1x model, tiered Deep for M1/M4/M5/M7/M11 vs Light for M2/M3/M6/M8/M9/M10, single authoritative full-suite re-run on final HEAD SHA).",
      chosenImpact: {
        pros: [
          "Cuts projected M1–M11 turn-billed premium by ~54% (~2,015 -> ~930) and wall-clock time by ~25–30% while keeping 100% independent audit coverage.",
          "SHA-pinned evidence + single authoritative Auditor re-run eliminates triple Testcontainers PG17 execution.",
          "Universal mode: 'plan' + SQL todos + 402 WIP-commit protocol prevent lost work and unreviewed execution."
        ],
        tradeoffs: [
          "Requires disciplined phase batching, prep digests, and strict adherence to <=40-line phase reports.",
          "Tiered Light audits rely on automated architecture + full test suites and escalate to Deep on any red finding."
        ],
        opsCost: "Governance/process discipline recorded in docs/plans/ and docs/assumptions-and-decisions.md; zero runtime cost."
      },
      alternatives: [
        {
          name: "1–3 commit micro-turns with Opus running every build/test and reading every diff",
          rejectedImpact: "Consumed 315 turn-billed premium on M1 alone (~1.15 Opus turns/commit) and triggered HTTP 402 quota stalls."
        },
        {
          name: "Parallel code branches across milestones",
          rejectedImpact: "Spec dependencies form a strict chain (M(n) builds on M(n-1)) and 4.8 GB CPU Docker cannot host parallel Testcontainers/Ollama stacks."
        }
      ],
      reversibility: "Easy — process rules in docs/plans/ can be adjusted per milestone (e.g. Option B in-turn subagent pilot).",
      codeRefs: [
        "docs/plans/delivery-plan.md",
        "docs/plans/credit-timing-audit.md",
        "docs/plans/assumptions-register.md",
        "docs/assumptions-and-decisions.md"
      ]
    }
  ],

  m4Remediations: [
    {
      id: "M4-R1",
      category: "M4 Audit Remediation",
      milestone: "M4",
      title: "Item 1: Pure-BCL System.Text.Json Schema Validator Replacing JsonSchema.Net",
      context:
        "During M4 implementation, tool argument JSON schema validation initially relied on JsonSchema.Net, whose transitive dependencies carried OSMFEULA commercial license terms—violating Hemou's permissive-only licensing policy.",
      decision:
        "Remove JsonSchema.Net completely and implement JsonSchemaToolArgumentValidator in pure BCL System.Text.Json, paired with ToolSchemaStartupValidator (an IHostedService that validates all registered tool schemas at host startup and fails closed on unknown schema keywords).",
      chosenImpact: {
        pros: [
          "Zero external schema-validation NuGet dependencies and zero OSMFEULA license exposure.",
          "Startup validation catches malformed or unsupported tool schemas immediately before serving requests."
        ],
        tradeoffs: [
          "Supports the deterministic JSON Schema subset required by Hemou tools rather than full JSON Schema Draft 2020-12."
        ],
        opsCost: "Zero runtime or dependency overhead; runs in microseconds per tool call."
      },
      alternatives: [
        {
          name: "Retain JsonSchema.Net with a license exception",
          rejectedImpact: "Violates repository permissive-only OSS policy and sets a precedent for commercial EULA transitives."
        },
        {
          name: "Skip schema validation and rely on downstream MockInternalApi 400 errors",
          rejectedImpact: "Allows malformed LLM tool arguments to trigger unnecessary HTTP calls and inconsistent error handling."
        }
      ],
      reversibility: "Easy — isolated behind IToolArgumentValidator.",
      codeRefs: [
        "docs/assumptions-and-decisions.md",
        "src/Hemou.Infrastructure/Workflow/JsonSchemaToolArgumentValidator.cs",
        "src/Hemou.Infrastructure/Workflow/ToolSchemaStartupValidator.cs",
        "src/Hemou.Application/Workflow/IToolArgumentValidator.cs"
      ]
    },
    {
      id: "M4-R2",
      category: "M4 Audit Remediation",
      milestone: "M4",
      title: "Item 2: Role-Gated Keycloak Scopes (fullScopeAllowed: false on hemou-web)",
      context:
        "With default Keycloak client scope settings (fullScopeAllowed: true), any authenticated user—including low-privilege Reader accounts—could receive workorders:read or changerequests:read scopes in their access token, weakening least-privilege defense-in-depth for downstream APIs.",
      decision:
        "Set fullScopeAllowed: false on the hemou-web client in infra/keycloak/hemou-realm.json and gate workorders:read and changerequests:read via explicit realm scopeMappings to Engineer, Approver, and Admin roles (while keeping assets:read available to Reader+). Verify this mapping continuously via KeycloakRealmJsonTests.",
      chosenImpact: {
        pros: [
          "Reader JWTs physically lack workorders:read and changerequests:read scopes, so downstream APIs deny them independently of Hemou.Api.",
          "Verified deterministically in CI by KeycloakRealmJsonTests without spinning up Keycloak."
        ],
        tradeoffs: [
          "Adding new tool scopes requires updating both hemou-realm.json scopeMappings and KeycloakRealmJsonTests."
        ],
        opsCost: "Zero runtime overhead; configuration enforced by Keycloak token issuance."
      },
      alternatives: [
        {
          name: "Leave fullScopeAllowed: true and filter scopes only inside Hemou.Api",
          rejectedImpact: "Issued JWTs remain over-scoped if ever reused or forwarded directly to internal APIs."
        }
      ],
      reversibility: "Easy — declarative Keycloak realm configuration.",
      codeRefs: [
        "docs/assumptions-and-decisions.md",
        "infra/keycloak/hemou-realm.json",
        "tests/Hemou.Api.Tests/KeycloakRealmJsonTests.cs",
        "src/Hemou.Application/Workflow/JwtScopeReader.cs"
      ]
    },
    {
      id: "M4-R4",
      category: "M4 Audit Remediation",
      milestone: "M4",
      title: "Item 4: GET /api/knowledge/documents/{id}/chunks Tightened to RequireAdmin + Document ACL",
      context:
        "The diagnostic chunk-inspection endpoint GET /api/knowledge/documents/{id}/chunks exposes raw chunk boundaries and extracted text. Allowing any Reader to enumerate chunks bypassed intended diagnostic restriction, while allowing Admin to bypass document ACLs would leak restricted documents.",
      decision:
        "Tighten GET /api/knowledge/documents/{id}/chunks in KnowledgeEndpoints to require RequireAdmin policy AND pass the caller's principals into ListDocumentChunksQuery: non-Admin callers receive 403 Forbidden, Admin callers without document ACL receive 404 Not Found (zero existence leak), and Admin callers with document ACL receive 200 OK.",
      chosenImpact: {
        pros: [
          "Prevents raw chunk scraping by regular Readers while preserving Hemou's strict rule that Admin does not bypass document ACLs.",
          "Enforces the exact 403 (RBAC) vs 404 (ACL) separation policy (X-03)."
        ],
        tradeoffs: [
          "Admins investigating chunking on a restricted document must hold an explicit ACL grant or audited override."
        ],
        opsCost: "Zero extra cost; uses existing authorization policy and principal overlap query."
      },
      alternatives: [
        {
          name: "Keep endpoint at RequireReader",
          rejectedImpact: "Exposes internal chunking structure unnecessarily to all readers."
        },
        {
          name: "RequireAdmin without document ACL check",
          rejectedImpact: "Violates LA-10 / ADR-0008 rule that Admin never silently bypasses document ACLs."
        }
      ],
      reversibility: "Easy — single endpoint policy attribute in KnowledgeEndpoints.",
      codeRefs: [
        "docs/assumptions-and-decisions.md",
        "src/Hemou.Api/Endpoints/KnowledgeEndpoints.cs",
        "src/Hemou.Application/Knowledge/Queries/ListDocumentChunksQuery.cs",
        "src/Hemou.Infrastructure/Knowledge/Queries/ListDocumentChunksHandler.cs"
      ]
    },
    {
      id: "M4-R8",
      category: "M4 Audit Remediation",
      milestone: "M4",
      title: "Item 8: Post-Tool Prompt Re-Budgeting (Hemou:Chat:MaxToolResultTokens = 1024)",
      context:
        "During M4, tool calls executed mid-turn could return large JSON payloads that pushed the final synthesis prompt past the 4096-token ContextWindowTokens budget on llama3.2:3b, risking silent context truncation of system security framing or retrieved citations.",
      decision:
        "Add Hemou:Chat:MaxToolResultTokens (default 1024 in ChatSettings) and implement post-tool prompt re-budgeting in StreamChatReplyHandler / PromptTokenBudgetAllocator: when tool outputs exceed remaining budget, truncate tool payloads safely inside their nonce-tagged <untrusted_source> delimiters first, then drop oldest conversation history turns if needed, while always preserving static system/security framing and grounded evidence.",
      chosenImpact: {
        pros: [
          "Guarantees the assembled post-tool prompt fits within ContextWindowTokens - OutputReserveTokens.",
          "Nonce-tagged untrusted delimiters stay intact even when large tool payloads are truncated."
        ],
        tradeoffs: [
          "Very verbose enterprise tool responses are truncated to MaxToolResultTokens during final answer synthesis."
        ],
        opsCost: "Zero extra infrastructure; configurable via Hemou:Chat:MaxToolResultTokens."
      },
      alternatives: [
        {
          name: "Pass unbounded tool JSON directly to Ollama",
          rejectedImpact: "Causes Ollama to silently evict system instructions or earlier retrieved evidence once 4096 tokens are exceeded."
        }
      ],
      reversibility: "Easy — single config threshold and deterministic budget allocator.",
      codeRefs: [
        "docs/assumptions-and-decisions.md",
        "src/Hemou.Api/Configuration/ChatSettings.cs",
        "src/Hemou.Application/Conversation/StreamChatReplyHandler.cs",
        "src/Hemou.Application/Conversation/PromptTokenBudgetAllocator.cs",
        "src/Hemou.Application/Conversation/RagPromptBuilder.cs"
      ]
    }
  ],

  m5Deviations: [
    {
      id: "M5-D1",
      category: "M5 Deviation",
      milestone: "M5",
      title: "Microsoft.Data.Sqlite Pinned to 10.0.15 (Fixing NU1903 GHSA-2m69-gcr7-jv3q)",
      context:
        "The initial M5 plan referenced Microsoft.Data.Sqlite 10.0.0 for Hemou.MockInternalApi's durable idempotency and catalog store, which pulled SQLitePCLRaw.lib.e_sqlite3 2.1.11 flagged by NuGet audit warning NU1903 (GHSA-2m69-gcr7-jv3q) under TreatWarningsAsErrors.",
      decision:
        "Pin Microsoft.Data.Sqlite to 10.0.15 (MIT) in Hemou.MockInternalApi.csproj instead of 10.0.0 so the build passes with 0 NuGet vulnerability advisories and -warnaserror.",
      chosenImpact: {
        pros: [
          "Eliminates NU1903 vulnerability warning cleanly while keeping MIT licensing and single-file SQLite transactions."
        ],
        tradeoffs: [
          "Minor patch-version bump ahead of the 10.0.0 baseline used by ASP.NET Core packages."
        ],
        opsCost: "None; drop-in NuGet patch upgrade."
      },
      alternatives: [
        {
          name: "Suppress NU1903 via NoWarn",
          rejectedImpact: "Leaves a known vulnerable native SQLite dependency in the build and weakens CI vulnerability gates."
        }
      ],
      reversibility: "Easy — single PackageReference version attribute in Hemou.MockInternalApi.csproj.",
      codeRefs: [
        "docs/assumptions-and-decisions.md",
        "src/Hemou.MockInternalApi/Hemou.MockInternalApi.csproj",
        "src/Hemou.MockInternalApi/SqliteEnterpriseStore.cs"
      ]
    },
    {
      id: "M5-D2",
      category: "M5 Deviation",
      milestone: "M5",
      title: "Added GET /work-orders/{id} in Hemou.MockInternalApi for Single-Record ETag Lookup",
      context:
        "UpdateWorkOrderTool requires fetching the current target work order's before-state and strong ETag (\"v{n}\") for ActionDiff capture and If-Match precondition verification. M4 MockInternalApi only exposed list-by-asset-tag, not single-record lookup.",
      decision:
        "Add GET /work-orders/{id} to Hemou.MockInternalApi (returning the work order JSON and strong ETag header) so UpdateWorkOrderTool can perform deterministic single-record state and ETag lookups during draft and reconfirmation checks.",
      chosenImpact: {
        pros: [
          "Enables exact before/after ActionDiff rendering and RFC 9110 If-Match stale-ETag detection (412 -> ReconfirmationRequired)."
        ],
        tradeoffs: [
          "Adds one extra GET route in the MockInternalApi test/demo double beyond the M4 route table."
        ],
        opsCost: "Negligible; single indexed SQLite lookup by primary key."
      },
      alternatives: [
        {
          name: "Scan list GET /work-orders?assetTag=... in UpdateWorkOrderTool",
          rejectedImpact: "Requires knowing the assetTag when updating by work-order ID and cannot return a single-resource HTTP ETag header cleanly."
        }
      ],
      reversibility: "Easy — additive route on Hemou.MockInternalApi.",
      codeRefs: [
        "docs/assumptions-and-decisions.md",
        "src/Hemou.MockInternalApi/Program.cs",
        "src/Hemou.Infrastructure/Workflow/UpdateWorkOrderTool.cs",
        "src/Hemou.Infrastructure/Workflow/MockInternalApiClient.cs"
      ]
    },
    {
      id: "M5-D3",
      category: "M5 Deviation",
      milestone: "M5",
      title: "KeycloakRealmJsonTests Extended to Resolve optionalClientScopes for Write Scopes",
      context:
        "M5 added optional write scopes (workorders:write, changerequests:write) to hemou-web so Approver/Admin logins can consent/receive write scopes without granting them by default to every client request. KeycloakRealmJsonTests previously checked only defaultClientScopes.",
      decision:
        "Extend KeycloakRealmJsonTests to resolve optionalClientScopes alongside defaultClientScopes when verifying role-gated scopeMappings for workorders:write and changerequests:write.",
      chosenImpact: {
        pros: [
          "Verifies that write scopes are optional on the public SPA client AND strictly mapped only to Approver/Admin roles."
        ],
        tradeoffs: [
          "Test helper must inspect both defaultClientScopes and optionalClientScopes arrays in hemou-realm.json."
        ],
        opsCost: "None; unit test enhancement only."
      },
      alternatives: [
        {
          name: "Move write scopes into defaultClientScopes",
          rejectedImpact: "Would cause non-approver sessions or minimal token requests to request write scopes unnecessarily."
        }
      ],
      reversibility: "Easy — test-only update matching Keycloak's optional scope model.",
      codeRefs: [
        "docs/assumptions-and-decisions.md",
        "tests/Hemou.Api.Tests/KeycloakRealmJsonTests.cs",
        "infra/keycloak/hemou-realm.json",
        "web/src/environments/environment.ts"
      ]
    },
    {
      id: "M5-D4",
      category: "M5 Deviation",
      milestone: "M5",
      title: "Contract & Adapter Placement for BoundedContextIsolationTests (CallerIdentityDto, IWorkflowToolCatalog, IDocumentAclChecker)",
      context:
        "Workflow handlers and approval read queries need caller identity details, tool metadata, and document-level ACL checks across involved_document_ids without violating BoundedContextIsolationTests (which forbids Workflow from referencing Identity or Knowledge Domain/Infrastructure directly).",
      decision:
        "Introduce CallerIdentityDto in Hemou.Application.Identity.Contracts, place IWorkflowToolCatalog and IDocumentAclChecker in Hemou.Application.Workflow.Contracts, and implement KnowledgeDocumentAclChecker in Hemou.Infrastructure.Knowledge.Queries so Workflow consumes only Application contracts while Knowledge owns its SQL checks.",
      chosenImpact: {
        pros: [
          "Zero cross-context Domain or Infrastructure coupling; BoundedContextIsolationTests remains 100% green.",
          "Unauthorized approval details return 404 consistently with Knowledge document ACLs."
        ],
        tradeoffs: [
          "ListApprovalsQuery performs application-layer post-filtering via IDocumentAclChecker rather than joining knowledge.documents in SQL (M5-A14)."
        ],
        opsCost: "Small extra batched ACL query on approval list/detail reads."
      },
      alternatives: [
        {
          name: "Join knowledge.documents directly from DapperApprovalReadStore",
          rejectedImpact: "Violates PersistenceSchemaConventionTests and BoundedContextIsolationTests."
        }
      ],
      reversibility: "Moderate — IDocumentAclChecker can later read a workflow-owned ACL projection if approval lists grow large.",
      codeRefs: [
        "docs/assumptions-and-decisions.md",
        "src/Hemou.Application/Identity/Contracts/CallerIdentityDto.cs",
        "src/Hemou.Application/Workflow/Contracts/IWorkflowToolCatalog.cs",
        "src/Hemou.Application/Workflow/Contracts/IDocumentAclChecker.cs",
        "src/Hemou.Infrastructure/Knowledge/Queries/KnowledgeDocumentAclChecker.cs",
        "tests/Hemou.Architecture.Tests/BoundedContextIsolationTests.cs"
      ]
    },
    {
      id: "M5-D5",
      category: "M5 Deviation",
      milestone: "M5",
      title: "EF Core ComplexProperty for ActionDiff in ApprovalRequestEntityConfiguration",
      context:
        "PersistenceSchemaConventionTests enforces strict EF Core table/column alignment with DbUp SQL migrations and forbids unconfigured shadow tables. Mapping ActionDiff as an owned entity (OwnsOne) can trigger EF owned-entity table-splitting/nullability quirks compared to flat columns on workflow.approval_requests.",
      decision:
        "Configure ActionDiff using EF Core ComplexProperty in ApprovalRequestEntityConfiguration, mapping TargetVersionETag, BeforeStateJson (jsonb), AfterStateJson (jsonb), and FinalValidatedArgsJson (jsonb) directly onto workflow.approval_requests columns.",
      chosenImpact: {
        pros: [
          "Treats ActionDiff as a true immutable value object without shadow primary keys or separate table overhead.",
          "Satisfies PersistenceSchemaConventionTests column-by-column against 0009_workflows_and_approvals.sql."
        ],
        tradeoffs: [
          "ComplexProperty instances are non-nullable on ApprovalRequest (always initialized at draft time)."
        ],
        opsCost: "None; cleaner SQL updates with zero extra joins."
      },
      alternatives: [
        {
          name: "Use OwnsOne or serialize the entire ActionDiff into a single JSONB blob",
          rejectedImpact: "OwnsOne introduces shadow-key conventions, while a single JSONB column would break explicit SQL column mapping for target_version_etag and before/after diffs."
        }
      ],
      reversibility: "Easy — internal to ApprovalRequestEntityConfiguration.",
      codeRefs: [
        "docs/assumptions-and-decisions.md",
        "src/Hemou.Infrastructure/Workflow/Persistence/ApprovalRequestEntityConfiguration.cs",
        "src/Hemou.Domain/Workflow/ActionDiff.cs",
        "src/Hemou.Infrastructure/Persistence/Migrations/0009_workflows_and_approvals.sql",
        "tests/Hemou.Architecture.Tests/PersistenceSchemaConventionTests.cs"
      ]
    },
    {
      id: "M5-D6",
      category: "M5 Deviation",
      milestone: "M5",
      title: "InMemoryToolRegistry.ListEnabledTools() Excludes M4 Placeholder create_work_order",
      context:
        "M4 defined a placeholder write tool create_work_order in InMemoryToolRegistry to prove that M4 InvokeReadToolHandler rejects write tools (workflow.write_tool_forbidden) in ZeroLeakAndToolSecurityTests. M5 shipped real write handlers only for create_change_request and update_work_order.",
      decision:
        "Keep create_work_order registered in InMemoryToolRegistry._tools so ZeroLeakAndToolSecurityTests continues verifying workflow.write_tool_forbidden on read-only paths, while filtering create_work_order out of InMemoryToolRegistry.ListEnabledTools() so LLM prompts and M5 workflow tool catalogs only advertise implemented write tools.",
      chosenImpact: {
        pros: [
          "Preserves M4 security regression test parity without exposing an unimplemented write tool to users or the LLM."
        ],
        tradeoffs: [
          "Minor special-case exclusion in ListEnabledTools() until create_work_order is implemented or retired."
        ],
        opsCost: "None."
      },
      alternatives: [
        {
          name: "Delete create_work_order from InMemoryToolRegistry or expose it as a live tool",
          rejectedImpact: "Deleting it breaks M4 ZeroLeakAndToolSecurityTests expectations, while exposing it would let LLMs propose a non-existent write operation."
        }
      ],
      reversibility: "Easy — single filter predicate in InMemoryToolRegistry.ListEnabledTools().",
      codeRefs: [
        "docs/assumptions-and-decisions.md",
        "src/Hemou.Infrastructure/Workflow/InMemoryToolRegistry.cs",
        "tests/Hemou.Security.Tests/ZeroLeakAndToolSecurityTests.cs"
      ]
    }
  ]
};

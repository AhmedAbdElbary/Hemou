# Hemou: Domain Model and Clean Architecture Specification

> Authoritative DDD + Clean Architecture specification for Hemou (`docs/PRD.md`). All backend milestones (M1–M12, plus host-level O1 A1 runtime role split) follow this bounded-context map, aggregate design, layer structure, and architectural rules.

---

## 1. Architectural Style and Solution Layout

Hemou is a **DDD + Clean Architecture modular monolith**. To keep project count manageable for learning while enforcing strict boundaries, the solution uses **layer projects** containing **bounded-context folders and namespaces**, guarded by automated architecture tests:

| Project | Layer | Responsibility | Allowed Dependencies |
| :--- | :--- | :--- | :--- |
| `Hemou.SharedKernel` | Shared Kernel | Minimal cross-context primitives: `AggregateRoot`, `IDomainEvent`, `Result`, `DomainError`, `Principal`, `AccessControlList`, base strongly-typed IDs | None (.NET BCL only) |
| `Hemou.Domain` | Domain | Bounded-context aggregates, entities, value objects, domain events, domain services, repository interfaces (`I*Repository`), domain invariants | `Hemou.SharedKernel` only (zero framework or vendor SDKs) |
| `Hemou.Application` | Application | Commands, queries, mediator handlers, command validators, application ports (e.g., `IKnowledgeSourceConnector`, `IBlobStore`, `IDocumentParser`, `IUnitOfWork`), integration event contracts, pipeline behaviors | `Hemou.Domain`, `Hemou.SharedKernel`, permissive Mediator & validation abstractions |
| `Hemou.Infrastructure` | Infrastructure | EF Core aggregate repositories (write side), Dapper/raw SQL query handlers (CQRS read side), DbUp SQL migrations (single schema owner), AI/Ollama/ONNX/Copilot SDK adapters, blob stores, parsers, Keycloak/HTTP clients | `Hemou.Application`, `Hemou.Domain`, `Hemou.SharedKernel` |
| `Hemou.Api` | Presentation / Host | ASP.NET Core Minimal API endpoints, SSE streaming, ProblemDetails, auth/RBAC middleware, DI composition root, startup option validation (`ValidateOnStart`) | `Hemou.Application`, `Hemou.Infrastructure` (composition root only) |
| `Hemou.Architecture.Tests` | Verification | Automated architecture tests (`NetArchTest` or `ArchUnitNET`, permissive license) enforcing inward dependency direction, Domain purity, and bounded-context isolation across **all layers including Infrastructure** (forbidding cross-context repository use and cross-context table access, while explicitly allowing references to other contexts' public Application contract namespaces and exempting the `Hemou.Api` composition root). Foreign-table isolation is enforced via a per-context schema/table-prefix convention (`knowledge_*`, `retrieval_*`, `conversation_*`, `workflow_*`, `audit_*`, `eval_*`, `code_*` or dedicated schemas) plus automated repository/query inspection tests. | Test references to all projects |

### Key Technical Decisions (Recorded as M1 ADRs)
- **Migration from M0 `Hemou.Core`:** In M1 Commit C0, `Hemou.Core` is split into `Hemou.SharedKernel`, `Hemou.Domain`, and `Hemou.Application`. Existing seams move to their proper layer: `SourceLocator`, `KnowledgeSourceKind`, `IndexProfile` → Domain value objects; `IKnowledgeSourceConnector`, `KnowledgeDocument` (connector output), `ChatRequest`, `ChatStreamEvent` → Application contracts. The `Document` aggregate arrives in M1 C7, not C0.
- **Mediator:** Uses the permissively licensed source-generated `Mediator` library (MIT; avoids MediatR v13+ commercial licensing) with pipeline behaviors for command validation, structured logging, and unit-of-work transaction management.
- **CQRS Persistence:** Write side persists aggregates through EF Core + Npgsql repositories (`Pgvector.EntityFrameworkCore` where needed); read side (hybrid search, document library lists, audit viewer, dashboards) uses Dapper/raw SQL query handlers. **DbUp SQL scripts remain the single source of truth for schema migrations**; EF Core maps existing tables and never generates migrations.
- **Knowledge ↔ Retrieval Projection Consistency (Decision X1):** Knowledge (`Document`, `RevisionGroup`, review corrections) and Retrieval's read projections (`ChunkProjection`, `DocumentMetadataProjection`) reside in the same Postgres database and must commit **atomically in one unit of work**. The Knowledge Application handler invokes a Retrieval-owned **public Application contract** (`IRetrievalProjectionWriter`) inside the same transaction using the shared database connection/unit of work — never via post-commit events. A crash or rollback between steps leaves neither side modified.
- **Domain & Integration Events:** Post-commit domain events are for lightweight in-process notifications only (never for Knowledge↔Retrieval index consistency). A **transactional outbox** is introduced in M6 for asynchronous cross-context integration events such as tamper-evident Audit and Track B (`SoftwareKnowledge` → `Retrieval`).
- **Validation Split:** Command/input shape validation lives in `Hemou.Application` (pipeline behavior); business invariants live inside `Hemou.Domain` aggregates; configuration validation stays on `ValidateOnStart`.

---

## 2. Bounded-Context Map

```mermaid
flowchart TB
    SK[Shared Kernel<br/>Principal · AccessControlList · Result · DomainError · IDomainEvent]

    subgraph Core["Core Domain Contexts"]
        K[Knowledge<br/>Sources · Blobs · Ingestion · Documents<br/>Doc Intelligence · Revisions · Review]
        R[Retrieval<br/>Index Profiles · Chunk Projections<br/>Hybrid Search · Reranker · Query Router]
        C[Conversation<br/>Conversations · Messages<br/>Citations · Feedback]
        W[Workflow<br/>Tools · Workflow Runs · Approvals]
    end

    subgraph Supporting["Supporting & Governance Contexts"]
        ID[Identity & Access<br/>OIDC/JWT · RBAC · Principal Resolution]
        A[Audit<br/>Hash-Chained Log · Verification · Redaction]
        E[Evaluation<br/>Golden Sets · Eval Runs · Quality Gates]
    end

    subgraph TrackB["Track B Context"]
        SW[Software Knowledge<br/>Git Repos · AST Symbols<br/>API Contracts · Service Graph]
    end

    K -->|Same-UoW Public Contract (X1):<br/>IRetrievalProjectionWriter| R
    R -.->|Integration Event:<br/>DocumentIndexingCompleted / DocumentRemovedFromIndex| K
    SW -->|Integration Events (Outbox):<br/>CodeUnitIndexedV1 / CodeUnitRemovedV1 / RepositoryAclChangedV1 / ApiContractReadyForIndexing| R
    R -->|Public Read Contract (M10):<br/>IServiceGraphReadService| SW
    C -->|Application Query Contract| R
    C -->|Application Command Contract| W
    ID -->|Principal / Policy Contract| K
    ID -->|Principal / Policy Contract| R
    ID -->|Principal / Policy Contract| C
    ID -->|Principal / Policy Contract| W
    K -.->|Audit Events (Outbox M6)| A
    C -.->|Audit Events (Outbox M6)| A
    W -.->|Audit Events (Outbox M6)| A
    C -.->|Feedback Events| E
    R -.->|Query Metrics| E
    K -.->|Metadata Accuracy| E
```

### Why Software Knowledge (Track B) Is a Separate Bounded Context
Software Knowledge (`M8`–`M10`) is modeled as its own bounded context rather than a sub-context inside Knowledge because:
1. Its ubiquitous language (`Repository`, `CommitSha`, `CodeSymbol`, `ApiOperation`, `NodeAssertion`, `GraphEdge`, `BlastRadius`) is fundamentally different from engineering document control (`Drawing`, `TitleBlock`, `RevisionGroup`, `Certificate`, `ReviewItem`).
2. Its sync lifecycle (Git commit-diff incremental sync, AST symbol extraction, dependency graph rebuilding) does not share invariants with engineering document ingestion or human metadata review.
3. Keeping it separate prevents `Knowledge` aggregates from accumulating software-only state while letting both contexts feed `Retrieval` uniformly via index projections (`docs`, `code`, `api_specs`) and integration events.

---

## 3. Ubiquitous Language Glossary

| Term | Context | Definition |
| :--- | :--- | :--- |
| **AccessControlList (ACL)** | Shared Kernel | Immutable set of allowed `Principal` entries (users, groups, roles); deny-by-default; never mutated by extracted document metadata. |
| **StoredBlob** | Knowledge | Immutable original file bytes addressed by SHA-256 content hash, reference-counted until all referencing documents are deleted. |
| **Document** | Knowledge | Managed knowledge artifact tracking processing level (`L0`–`L4`), status, content hash, parser/classifier/extractor versions, extracted metadata, and ACL. |
| **RevisionGroup** | Knowledge | Logical grouping of documents sharing an identity key (e.g., drawing number + sheet), owning the single `CurrentDocumentId`. |
| **ReviewItem** | Knowledge | Human-in-the-loop verification task for a low-confidence classification or extracted field; accepted corrections are versioned and immune to overwrite. |
| **IngestionJob** | Knowledge | Durable, claimable unit of ingestion or re-processing work for one source, ensuring at most one active job per source. |
| **ChunkProjection** | Retrieval | Read/search projection owned by Retrieval holding chunk text, Retrieval-owned `ChunkLocator` (mapped from Application contract data, never Knowledge's Domain `BlockLocator`), embedding vector, `tsvector`, denormalized `document_type`, `is_current_revision`, and ACL copy. **Not** an entity inside `Document`. Maintained atomically with Knowledge under Decision X1. |
| **DocumentMetadataProjection** | Retrieval | Retrieval-owned read projection of document metadata (type, source, revision status, ACL, type-specific fields needed for filters and `FR-RET-6`), maintained atomically under Decision X1 so Retrieval never joins into Knowledge tables. |
| **IndexProfile** | Retrieval | Named retrieval/indexing configuration (`docs`, `code`, `api_specs`) defining embedding model, dimensions, FTS config, chunking budget, and ranking weights. |
| **Conversation** | Conversation | User-owned multi-turn Q&A session storing messages, verified `Citation` references, and optional answer `Feedback`. |
| **WorkflowRun** | Workflow | Stateful, pause/resume multi-step agent execution coordinating read tools and approval-gated write tools. |
| **ApprovalRequest** | Workflow | Expiring human decision gate for a proposed write action showing before/after diff, enforcing separation of duties and exactly-once execution via idempotency key. |
| **AuditEntry** | Audit | Append-only, hash-chained record linking to the previous entry's SHA-256 hash to provide tamper evidence. |
| **EvalRun** | Evaluation | Automated quality measurement run against a golden dataset computing faithfulness, recall, citation precision, and metadata accuracy. |
| **Repository** | Software Knowledge | Tracked Git repository with commit sync cursor, branch, and repository-level ACL mapping. |
| **ServiceGraph** | Software Knowledge | Directed dependency graph of canonical nodes (services, endpoints, channels, events, schemas, datastores), repository-owned `NodeAssertion`s, and `GraphEdge`s (HTTP, gRPC, AMQP/Kafka, SQL) supporting GraphRAG and blast-radius analysis. An edge `from → to` means `from` depends on `to`; impact follows edges upstream. |

---

## 4. Aggregate Candidate Decisions

| Candidate | Decision | Context | Rationale (One-Line) |
| :--- | :--- | :--- | :--- |
| `StoredBlob` | **Confirmed Aggregate Root** | Knowledge | Enforces content-addressed immutability and reference-count invariant before garbage collection. |
| `Document` | **Confirmed Aggregate Root** | Knowledge | Enforces processing level/status transitions, version tracking, human-correction protection, and ACL-isolation invariant (chunks live outside in Retrieval). |
| `IngestionJob` | **Confirmed Aggregate Root** | Knowledge | Enforces job state machine (`Queued` → `Running` → `Completed`/`Failed`), progress counters, and single-active-job-per-source rule. |
| `RevisionGroup` | **Confirmed Aggregate Root** | Knowledge | Owns `CurrentDocumentId` as single source of truth so concurrent ingestion cannot create two current revisions. |
| `ReviewItem` | **Confirmed Aggregate Root** | Knowledge | Enforces single resolution lifecycle (`Pending` → `Accepted`/`Corrected`/`Rejected`) and auditability of reviewer decisions. |
| `FormatDefinition` / `DocumentTypeDefinition` | **Value Objects (Config)** | Knowledge | Configuration-driven value objects validated at startup (persisted admin snapshots added in M7). |
| `Chunk` / Embeddings | **Read/Index Projection (Not Aggregate Entity)** | Retrieval | Owned by Retrieval as an atomically rebuilt projection; avoids loading thousands of chunks per `Document` aggregate. |
| `Conversation` | **Confirmed Aggregate Root** | Conversation | Owns its `Message` entities, `Citation` value objects, and `Feedback` entries, enforcing per-user ownership. |
| `WorkflowRun` | **Confirmed Aggregate Root** | Workflow | Owns step execution state and pause/resume transitions independently of approval lifecycle. |
| `ApprovalRequest` | **Confirmed Aggregate Root** | Workflow | Enforces separation of duties, expiry, single decision transition, and exactly-once execution via `IdempotencyKey`. |
| `AuditEntry` | **Confirmed Aggregate Root (Append-Only)** | Audit | Enforces immutability (no update/delete) and cryptographic `PreviousHash` → `EntryHash` chain continuity. |
| `DataSubjectRequest` | **Confirmed Aggregate Root (M11)** | Identity & Access | Tracks GDPR-style DSR `Export` / `Delete` lifecycle and authorization invariants (self-service or audited `Admin`); coordinates cross-context deletion/redaction via the M6 outbox without breaking the audit chain. |
| `EvalRun` | **Confirmed Aggregate Root** | Evaluation | Owns its `EvalResult` items and threshold pass/fail verdict for a golden dataset run. |
| `Repository` | **Confirmed Aggregate Root** | Software Knowledge | Owns Git sync cursor (`LastSyncedCommit`), branch, and repo ACL mapping (M8). |
| `RepositoryGraphSlice` | **Confirmed Aggregate Root** | Software Knowledge | One repository's graph contribution at one commit (node assertions + edges). Repository-scoped writes avoid contention on shared canonical nodes; blast radius is read with recursive SQL CTEs (M10, [ADR 0014](adr/0014-postgres-service-graph-and-graphrag.md)). |

---

## 5. Per-Context Domain Specification

### 5.1 Knowledge Context (`M1`, `M2`, `M4`, `M7`)
- **Aggregates:**
  - `StoredBlob` (M1): root `StoredBlob`; VOs: `BlobHash` (SHA-256), `ByteSize`, `MimeType`. **Invariants:** hash matches content; cannot be deleted while `ReferenceCount > 0`.
  - `Document` (M1, extended M2/M7): root `Document`; child entities: `ExtractedField` (M2); VOs: `DocumentId`, `SourceLocator`, `KnowledgeSourceKind`, `ProcessingLevel`, `DocumentStatus`, `ContentHash`, `DocumentTypeName`, `ExtractedFieldValue`, `BoundingBox`, `VersionStamp` (parser/classifier/extractor versions), `AccessControlList`. **Invariants:** ACL is non-empty (deny-by-default); metadata extraction can never mutate ACL; human-corrected `ExtractedField` cannot be overwritten by automated re-processing; invalid status transitions are rejected.
  - `IngestionJob` (M1): root `IngestionJob`; VOs: `JobId`, `SourceName`, `JobStatus`, `ProgressCounters`. **Invariants:** at most one `Queued` or `Running` job per source; counters are non-negative and monotonic within a run.
  - `RevisionGroup` (M2): root `RevisionGroup`; VOs: `RevisionIdentityKey`, `RevisionLabel`. **Invariants:** `CurrentDocumentId` points to exactly one highest-ranked valid revision; unrecognized revision labels never become current automatically.
  - `ReviewItem` (M2): root `ReviewItem`; VOs: `ReviewDecision`, `ReviewStatus`. **Invariants:** a resolved item cannot be resolved again; `Corrected` decision requires a non-empty value and reviewer principal.
- **Configuration Value Objects:** `FormatDefinition` (M1), `DocumentTypeDefinition` (M2), `FieldSchemaDefinition` (M2), `TitleBlockTemplate` (M2), `SourceDefinition` (M1).
- **Domain Events (post-commit notifications only):** `BlobStored`, `DocumentStoredAtL0`, `DocumentParsed`, `DocumentClassified`, `DocumentMetadataExtracted`, `DocumentAclUpdated`, `DocumentDeleted`, `RevisionCurrentChanged`, `ReviewItemCreated`, `ReviewItemResolved`, `IngestionJobCompleted`.
- **Cross-Context Projection Sync (Decision X1 — same UoW):** Knowledge Application handlers invoke Retrieval's public Application contract (`IRetrievalProjectionWriter`) inside the same Postgres transaction/unit of work to atomically upsert/replace chunks, update metadata projections, sync ACLs, flip `is_current_revision`, or remove a document from the index.
- **Integration Events (asynchronous notifications / Audit outbox in M6):** Knowledge emits `DocumentReadyForIndexing` (for external/async observers), `DocumentAclChanged`, `DocumentRevisionStatusChanged`, `DocumentRemovedFromIndex` (distinct from domain `DocumentDeleted`), and `MetadataCorrectionApplied`. Retrieval emits `DocumentIndexingCompleted` after projection writes.
- **Commands / Queries:** `StartIngestionJobCommand`, `ReprocessDocumentsCommand`, `UploadDocumentCommand` (M4), `SubmitReviewDecisionCommand` (M2); `ListDocumentsQuery`, `GetDocumentDetailQuery`, `GetDocumentPreviewQuery` (M3), `DownloadDocumentQuery`, `ListIngestionJobsQuery`, `ListReviewItemsQuery` (M2).
- **Repositories:** `IStoredBlobRepository`, `IDocumentRepository`, `IIngestionJobRepository`, `IRevisionGroupRepository`, `IReviewItemRepository`.

### 5.2 Retrieval Context (`M1` projection, `M3`, `M8`, `M9`, `M10`)
- **Projections & Value Objects (no mutable business aggregate; CQRS index/query context):**
  - `ChunkProjection` (M1/M3): owned by Retrieval; stores chunk text, Retrieval-owned `ChunkLocator` (mapped from public Application contract DTOs — never stores Knowledge's Domain `BlockLocator`), `IndexProfileName`, embedding vector, `embedding_model`, `fts_config`, `tsvector`, `AccessControlList`, `document_type` (default `Generic` in M1), `is_current_revision` (default `true` in M1). **Invariants:** vector length matches profile `EmbeddingDimensions`; rebuilt atomically with Knowledge inside the same UoW (Decision X1); every query pre-filters `AccessControlList` in SQL before ranking.
  - `DocumentMetadataProjection` (M3): owned by Retrieval; stores document type, source, revision status, ACL, and type-specific metadata fields required for `FR-RET-3` filters and `FR-RET-6` structured queries, updated atomically with Knowledge under Decision X1 so Retrieval never joins into Knowledge tables.
  - `IndexProfile` (M0/M1/M3/M8/M9): VO holding model, dimensions, FTS config, chunking budget, and hybrid weights (`docs`, `code`, `api_specs`).
  - `QueryRoutingPlan` (M3 seam, M9 full): VO selecting target profiles, metadata filters, and structured-vs-hybrid execution.
  - `RoutingReason` (M9): enum recording why a plan was chosen (`ManualOverride`, `StructuredMetadata`, `ApiIntent`, `EventIntent`, `RpcIntent`, `CodeIntent`, `DocsIntent`, `MixedIntent`, `LlmClassified`, `Fallback`).
  - **M9 router:** `RuleAndLlmQueryRouter` (`IQueryRouter`) applies manual chat `scopes` first, then deterministic rules; optional LLM classification (`Hemou:Retrieval:Router:EnableLlmClassification`) is off by default and falls back to configured default profiles. Each routed profile runs as a separate ACL-pre-filtered hybrid branch with its own embeddings, fused with rank-only RRF (ADR 0013).
- **Public Application Contracts & Services:** `IRetrievalProjectionWriter` (public Application contract invoked by Knowledge inside the shared UoW transaction under Decision X1 for atomic chunk + metadata projection replace, ACL sync, revision-status flip, and removal), `IHybridSearchReadStore` (Dapper/raw SQL), `IMetadataQueryReadStore` (allow-listed parameterized Dapper query against Retrieval's `DocumentMetadataProjection`), `IReranker`, `IQueryRouter`, `IGraphRagExpander` (M10; reads the graph only through `IServiceGraphReadService`).
- **Queries:** `HybridSearchQuery` (M3), `StructuredMetadataQuery` (M3), `RouteQueryCommand`/`Query` (M9). M10 GraphRAG expansion runs inside chat retrieval for `ImpactIntent` questions rather than as a separate query.

### 5.3 Conversation Context (`M0` baseline, `M3`, `M4`, `M6`)
- **Aggregates:**
  - `Conversation` (M3, user-scoped M4): root `Conversation`; child entities: `Message`, `Feedback` (M6); VOs: `ConversationId`, `ConversationTitle`, `Citation` (doc id, title, doc number, revision, clause/section, page, bbox, chunk id), `FeedbackRating`. **Invariants:** only owner principal can read, rename, append, or delete; citations must reference chunk IDs actually returned by Retrieval; at most one `Feedback` per `(MessageId, UserPrincipal)`.
- **Domain Events:** `ConversationCreated`, `MessageAppended`, `AnswerFeedbackRecorded` (M6).
- **Integration Events:** `ChatTurnCompleted` (to Audit M6), `FeedbackSubmitted` (to Evaluation M6).
- **Commands / Queries:** `StreamChatReplyCommand` (M0/M3), `RenameConversationCommand` (M3), `DeleteConversationCommand` (M3), `SubmitFeedbackCommand` (M6); `ListConversationsQuery` (M3), `GetConversationQuery` (M3).
- **Repositories:** `IConversationRepository`.

### 5.4 Workflow Context (`M4`, `M5`)
- **Aggregates:**
  - `WorkflowRun` (M5): root `WorkflowRun`; child entities: `WorkflowStep`; VOs: `WorkflowRunId`, `WorkflowStatus`, `SerializedAgentState`. **Invariants:** cannot resume a completed/cancelled run; pauses automatically when a write tool requires approval.
  - `ApprovalRequest` (M5): root `ApprovalRequest`; VOs: `ApprovalId`, `IdempotencyKey`, `ActionDiff` (before/after), `ApprovalStatus`, `ExpiresAt`. **Invariants:** **executes at most once** (enforced by `IdempotencyKey` and state transition `Pending` → `Approved` → `Executed`); expired requests cannot be approved; requester cannot approve own request when separation-of-duties is enabled; rejected requests never execute.
- **Value Objects:** `ToolDefinition` (M4: name, description, JSON schema, `Read`/`Write` classification, required JWT scopes).
- **Domain Events:** `ReadToolExecuted` (M4), `WorkflowPausedForApproval` (M5), `ApprovalGranted` (M5), `ApprovalRejected` (M5), `WriteToolExecuted` (M5).
- **Integration Events:** `ToolInvocationAudited` (M4/M6), `ApprovalDecisionAudited` (M5/M6), `ApprovalStatusChanged` (real-time UI M5).
- **Commands / Queries:** `InvokeReadToolCommand` (M4), `StartWorkflowCommand` (M5), `DecideApprovalCommand` (M5: Approve, EditAndApprove, Reject); `ListPendingApprovalsQuery` (M5), `GetWorkflowRunQuery` (M5).
- **Repositories:** `IWorkflowRunRepository`, `IApprovalRequestRepository`.

### 5.5 Identity & Access Context (`M4`, `M11`)
- **Model:** Policy, principal resolution, and data-subject rights context (no local user-password store; Keycloak is the OIDC IdP).
- **Aggregates:**
  - `DataSubjectRequest` (introduced in `M11`): root `DataSubjectRequest`; VOs: `DsrRequestId`, `DsrRequestType` (`Export` | `Delete`), `DsrStatus` (`Pending` | `Completed` | `Failed`). **Invariants:** non-admin callers may request export/deletion only for their own `SubjectUserId` (`Admin` actions for another subject are always audited); `Delete` coordinates deletion of user-generated data, actor pseudonymization on retained workflow/approval evidence, atomic metadata+search redaction of M2 PII-tagged fields (per X1), retention of original blob files under retention policy, and M6 audit payload tombstoning without breaking the `AuditEntry` hash chain.
- **Value Objects / Contracts:** `AuthenticatedUser` (subject, username, roles, groups → `Principal` set), `HemouRole` (`Reader`, `Engineer`, `DocumentController`, `Approver`, `Admin`), `AclOverrideRule`, `AccessReviewSnapshot` (`M11`).
- **Application Ports:** `ICurrentUserAccessor`, `IUserTokenAccessor` (for JWT pass-through / OBO in M4 tools; never logs tokens).
- **Domain Events:** `DataSubjectExportCompleted` (`M11`), `DataSubjectDeletionCompleted` (`M11`), `AccessReviewExported` (`M11`).
- **Integration Events (via M6 outbox):** `UserDataDeletionRequestedV1` (`M11`, `Identity & Access` → `Conversation`, `Workflow`, `Knowledge`, `Audit`).
- **Commands / Queries:** `GetCurrentUserProfileQuery` (M4), `UpdateDocumentAclOverrideCommand` (M4/M7), `ExportUserDataCommand` (`M11`), `DeleteUserDataCommand` (`M11`), `GetDataSubjectRequestQuery` (`M11`), `GenerateAccessReviewReportQuery` (`M11`).
- **Repositories:** `IDataSubjectRequestRepository` (`M11`).

### 5.6 Audit Context (`M6`)
- **Aggregates:**
  - `AuditEntry` (M6): root `AuditEntry` (append-only); VOs: `AuditEntryId`, `SequenceNumber`, `AuditAction`, `ActorPrincipal`, `RedactedPayload`, `PreviousHash`, `EntryHash`. **Invariants:** strictly append-only (updates/deletes forbidden); `EntryHash = SHA-256(PreviousHash + canonical payload + timestamp + sequence)`; sensitive fields and document content are redacted before persistence.
- **Domain Services:** `AuditChainVerifier` (recomputes hashes over a range to detect tampering).
- **Commands / Queries:** `AppendAuditEntryCommand` (internal/outbox consumer), `VerifyAuditChainQuery`, `SearchAuditEntriesQuery` (Dapper read side), `ExportAuditLogQuery`.
- **Repositories:** `IAuditEntryRepository` (append + range read only; no update/delete methods).

### 5.7 Evaluation Context (`M6`)
- **Aggregates:**
  - `EvalRun` (M6): root `EvalRun`; child entities: `EvalResult`; VOs: `EvalRunId`, `DatasetVersion`, `MetricScores` (faithfulness, relevance, recall@10, precision, citation precision, metadata accuracy, latency, token cost), `EvalStatus`. **Invariants:** cannot finalize without all dataset items scored; pass/fail verdict is computed deterministically against configured PRD section 1.5 thresholds.
- **Commands / Queries:** `StartEvalRunCommand`, `ExportEvalReportCommand`; `ListEvalRunsQuery`, `GetEvalRunDetailQuery`.
- **Repositories:** `IEvalRunRepository`.

### 5.8 Software Knowledge Context — Track B (`M8`, `M9`, `M10`)
- **Aggregates:**
  - `Repository` (M8): root `Repository`; VOs: `RepoId`, `RemoteUrl`, `Branch`, `CommitSha`, `AclFingerprint`, `AccessControlList`. **Invariants:** incremental sync advances `LastSyncedCommitSha` only after indexing succeeds; detects ACL-only changes separately from commits without re-embedding; never exposes raw Git credentials.
  - `CodeUnit` (M8): root `CodeUnit`; VOs: `CodeUnitId`, `RepositoryId`, `RelativePath`, `Language`, `FileHash`, `SymbolDescriptor` (`SymbolKind`, `FullyQualifiedName`, `Signature`, `LineRange`, `DocComment`). **Invariants:** `LineRange` requires `StartLine >= 1` and `StartLine <= EndLine`; strictly inherits `Repository.AccessControlList`.
  - `ApiContract` (M9): root `ApiContract`; VOs: `ApiContractId`, `ContractKind` (`OpenApi`, `AsyncApi`, `Protobuf`), `ContractVersion`, `DependencyFingerprint`, `ApiContractDefinition`, `SecuritySchemeDefinition` (`SecuritySchemeType`: apiKey, http basic/bearer, oauth2 with scopes, openIdConnect, mutualTLS), `ApiOperationDescriptor` (`ApiOperationKind`: `HttpEndpoint`, `AsyncChannel`, `RpcMethod`, `MessageSchema`), `EffectiveAuthRequirement` (`AuthRequirementKind`: `Unknown`, `Anonymous`, `Requirements` as OR of `AuthRequirementAlternative` AND-groups of `AuthSchemeRequirement` with scopes), `AccessControlList`. **Invariants:** parsed only from the immutable commit snapshot (`ImmutableSnapshotRefResolver`: no URIs, absolute/UNC paths, or symlink escapes; bounded size/depth/time); missing security declarations are `Unknown` and never `Anonymous` (only an explicit `security: []` is anonymous); re-indexed only when `FileHash` or `DependencyFingerprint` changes; strictly inherits `Repository.AccessControlList` (ACL-only changes do not re-embed).
  - `RepositoryGraphSlice` (M10): root `RepositoryGraphSlice` (one repository at one commit); entities: `NodeAssertion` (canonical key, node kind, display name, `GraphProvenance` `Declared`/`Inferred`/`Unresolved`, confidence, evidence), `GraphEdge` (from/to canonical keys, `GraphEdgeKind` `Calls`/`Publishes`/`Consumes`/`OwnsEndpoint`/`OwnsSchema`/`UsesPayloadSchema`/`ReadsWrites`, `GraphProtocol` `http`/`grpc`/`amqp`/`kafka`/`sql`/`other`); VOs: `CanonicalNodeKey`, `EvidenceLocator` (repository, path, line range, commit SHA). Canonical identity lives in `service_nodes` rows shared across repositories. **Invariants:** nodes merge only on an identical canonical key or configured alias; one assertion per key (declared > inferred > unresolved) and one edge per (from, to, kind, protocol); no self-loops; every edge carries commit-pinned evidence; a write is applied only if its `acl_version` is not older than the stored slice, and a removal leaves a tombstone.
- **Integration Events:** `CodeUnitIndexedV1`, `CodeUnitRemovedV1`, `RepositoryAclChangedV1` (M8 → Retrieval `code` profile), `ApiContractIndexedV1`, `ApiContractRemovedV1`, `ApiContractAclChangedV1` (M9 → Retrieval `api_specs` profile via outbox). M10 adds no integration event: Retrieval GraphRAG reads the graph live through the public `IServiceGraphReadService` contract.
- **Commands / Queries:** `SyncRepositoryCommand` (M8), `SyncRepositoryContractsCommand` (M9), `RebuildRepositoryGraphSliceCommand` (M10); `ListRepositoriesQuery` (M8), `SearchCodeSymbolsQuery` (M8), `GetCodeSnapshotSourceQuery` (M8), `ListApiContractsQuery`, `GetApiContractQuery` (M9); `IServiceGraphReadService` (M10: `SearchNodesAsync`, `GetImpactAsync` via bounded recursive SQL CTE with per-hop ACL, `GetEdgeEvidenceAsync`, `GetLimits`).
- **Repositories:** `IRepositoryStore`, `ICodeUnitRepository`, `IApiContractRepository`, `IServiceGraphRepository` (M10, Dapper, per-repository advisory lock).

### 5.9 External AI Ingestion Governance (`M12`)
- **Domain Value Objects & Policies:**
  - `DataClassification` (`Public` | `Internal` | `Confidential` | `Restricted`, default `Internal`) on `admin_sources`, inherited by ingested documents.
  - `ExternalAiEgressPolicy`: evaluates `(source, provider, stage, hasLocalFallback, dimensionsMatch)` → `Allow` | `FallbackLocal` | `Deny(reason)`. External egress is allowed only when `allow_external_ai_egress = true` and classification is `Public` or `Internal`.
  - `RedactedSecret`: non-leaking secret wrapper (`ToString()` → `"***"`) resolved from `env:NAME` or `file:NAME` via `ISecretResolver`.
- **Integration Events:** `ExternalAiIngestionAuditedV1` (provider ID/kind, model, stage, source, document ID, token counts, latency, outcome/denial reason; zero prompts, keys, or query strings).

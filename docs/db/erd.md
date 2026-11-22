# Hemou Database Entity Relationship Diagram (ERD)

> **Source of Truth:** DbUp embedded SQL migrations in [`src/Hemou.Infrastructure/Persistence/Migrations/`](../../src/Hemou.Infrastructure/Persistence/Migrations/) (`0001`–`0009`), [`DbMigrationRunner.cs`](../../src/Hemou.Infrastructure/Persistence/DbMigrationRunner.cs), and EF Core entity configurations in `HemouWriteDbContext` (`src/Hemou.Infrastructure/Knowledge/**/*EntityConfiguration.cs`, `src/Hemou.Infrastructure/Conversation/Persistence/*EntityConfiguration.cs`, `src/Hemou.Infrastructure/Workflow/Persistence/*EntityConfiguration.cs`).
>
> **Current Sync State:** Milestones **M1 + M2 + M3 + M4 + M5** (`0001_initial_schema.sql` through `0009_workflows_and_approvals.sql`) | Verified at commit `39ebee08` (`39ebee089b59900a4a1d9e757bacee5c594e5741`)
> **Database Engine:** PostgreSQL + `pgvector` (`vector`) + `btree_gist`
> **Architecture References:** [Domain Model](../domain-model.md) · [Architecture](../architecture.md) · [ADR-0003 (CQRS / DbUp)](../adr/0003-cqrs-efcore-write-dapper-read-dbup.md) · [ADR-0005 (SKIP LOCKED Queue)](../adr/0005-postgres-skip-locked-queue.md) · [ADR-0006 (Document Intelligence & Revision Sync)](../adr/0006-layered-document-intelligence.md) · [ADR-0007 (Hybrid Retrieval & Cited Answers)](../adr/0007-hybrid-retrieval-and-cited-answers.md) · [ADR-0008 (OIDC/PKCE, RBAC & Tool Forwarding)](../adr/0008-oidc-jwt-passthrough-and-rbac.md) · [ADR-0009 (Agent Framework Workflows & Approval Gates)](../adr/0009-agent-framework-workflows-and-approval-gates.md)

---

## Inventory Summary (Migrations `0001`–`0009`)

| Category | Count | Details |
| :--- | :---: | :--- |
| **PostgreSQL Extensions** | 2 | `vector` (`0001`), `btree_gist` (`0005`) |
| **Schemas** | 5 | `knowledge` (6 tables), `retrieval` (2 tables), `conversation` (3 tables), `workflow` (3 tables), `hemou_meta` (1 DbUp journal table) |
| **Tables** | 15 | 14 application/domain tables + 1 DbUp metadata table (184 total columns) |
| **Enforced SQL Foreign Keys** | 9 | 5 intra-`knowledge` + 2 intra-`conversation` + 2 intra-`workflow` (0 cross-schema FKs) |
| **Logical References (NO SQL FK)** | 8 | **7 Cross-Context:** 2 Decision X1 same-UoW projections (`retrieval.chunks.document_id`, `retrieval.document_metadata.document_id` → `knowledge.documents.id`), 2 citation evidence refs (`conversation.message_citations.chunk_id` → `retrieval.chunks.id`, `document_id` → `knowledge.documents.id`), 3 workflow refs (`workflow.workflow_runs.conversation_id` → `conversation.conversations.id`, `workflow.workflow_runs.involved_document_ids[]` & `workflow.approval_requests.involved_document_ids[]` → `knowledge.documents.id`)<br>**1 Intra-`knowledge`:** `knowledge.ingestion_jobs.target_document_id` → `knowledge.documents.id` (`0007`, nullable for `SingleDocument` upload/reprocess jobs) |
| **Primary Keys** | 15 | One per table |
| **Table-Level `UNIQUE` Constraints** | 6 | `(source, external_id)`, `(document_id, ordinal)`, `(identity_key)`, `(document_id, field_name)`, `(workflow_run_id, ordinal)`, `uq_approval_requests_idempotency_key (idempotency_key)` |
| **Exclusion (`EXCLUDE`) Constraints** | 1 | `ex_documents_single_current` (`GiST`, `DEFERRABLE INITIALLY DEFERRED`, `0005`) |
| **Column `CHECK` Constraints** | 25 | Across `blobs` (3), `documents` (3), `chunks` (2), `document_metadata` (1), `ingestion_jobs` (6), `extracted_fields` (4), `review_items` (2), `workflow_runs` (1), `workflow_steps` (2), `approval_requests` (1) |
| **Stored Generated Columns** | 1 | `retrieval.chunks.tsv` (`tsvector GENERATED ALWAYS AS (to_tsvector(fts_config, content)) STORED`) |
| **Active Explicit Indexes (`CREATE [UNIQUE] INDEX`)** | 25 | 5 `GIN`, 17 `btree`, 2 partial unique `btree` (`ux_knowledge_ingestion_jobs_active_source` redefined in `0007` to exclude `SingleDocument`), 1 partial expression `HNSW` (`ux_knowledge_documents_current_revision` from `0004` dropped in `0005`) |
| **ANN Vector Indexes (`HNSW` / `IVFFlat`)** | 1 | `ix_retrieval_chunks_docs_hnsw` on `retrieval.chunks` (`docs` profile `vector(1024)` cast, `0006`; verified by `OnlyDocsPartialHnswIndex_ExistsInDatabase`). `code` (M8) and `api_specs` (M9) HNSW indexes remain deferred. |

---

## 1. Cross-Schema Overview Diagram

Solid lines (`--`) denote **enforced PostgreSQL Foreign Keys** (strictly within a single bounded-context schema). Dashed lines (`..`) denote **Logical References** with **no** SQL FK — Decision X1 cross-context projections synchronized atomically inside the same `EfCoreUnitOfWork` + `IDbSession` PostgreSQL transaction (`retrieval.*` → `knowledge.documents`), citation evidence pointers re-verified against ACLs on every read (`conversation.message_citations` → `retrieval.chunks` / `knowledge.documents`), workflow cross-context references (`workflow.workflow_runs.conversation_id` → `conversation.conversations.id` and `involved_document_ids[]` → `knowledge.documents.id`, ACL-checked via `IDocumentAclChecker`), and the nullable `knowledge.ingestion_jobs.target_document_id` pointer for `SingleDocument` jobs (`0007`).

```mermaid
erDiagram
    knowledge_blobs {
        char_64 hash PK "char(64) SHA-256 hex"
        bigint size_bytes "NOT NULL, >= 0"
        text mime_type "NOT NULL"
        int reference_count "NOT NULL, >= 0"
    }

    knowledge_documents {
        uuid id PK
        text source UK "UNIQUE(source, external_id)"
        text external_id UK "UNIQUE(source, external_id)"
        char_64 blob_hash FK "-> knowledge.blobs.hash"
        uuid revision_group_id FK "NULL, -> knowledge.revision_groups.id"
        text document_type "DEFAULT 'Generic'"
        bool is_current_revision "DEFAULT true"
        text_array allowed_principals "text[], non-empty"
        bool acl_overridden "DEFAULT false (0008)"
        int version "concurrency token"
    }

    knowledge_revision_groups {
        uuid id PK
        text identity_key UK "UNIQUE"
        text document_type "NOT NULL"
        uuid current_document_id FK "NULL, DEFERRABLE -> knowledge.documents.id"
        int version "concurrency token"
    }

    knowledge_extracted_fields {
        uuid id PK
        uuid document_id FK, UK "UNIQUE(document_id, field_name)"
        text field_name UK "UNIQUE(document_id, field_name)"
        text value "NOT NULL"
        double_precision confidence "0.0..1.0"
        bool is_human_corrected "DEFAULT false"
        int version "concurrency token"
    }

    knowledge_review_items {
        uuid id PK
        uuid document_id FK "-> knowledge.documents.id"
        text field_name "NULL"
        text reason "NOT NULL"
        text status "Pending|Accepted|Corrected|Rejected"
        int version "concurrency token"
    }

    knowledge_ingestion_jobs {
        uuid id PK
        text source "partial unique while Queued|Running & kind <> SingleDocument (0007)"
        text kind "NOT NULL (Full|Incremental|Reindex|SingleDocument)"
        text status "NOT NULL"
        uuid lease_token "NULL, fencing token (0002)"
        text created_by "NULL, uploader/requester subject (0007)"
        uuid target_document_id "NULL, logical ref -> knowledge.documents.id (NO SQL FK, 0007)"
        int version "concurrency token"
    }

    retrieval_chunks {
        uuid id PK
        uuid document_id UK "Decision X1 logical ref -> knowledge.documents.id (NO SQL FK)"
        int ordinal UK "UNIQUE(document_id, ordinal)"
        vector embedding "unfixed dims (atttypmod=-1), partial HNSW docs(1024)"
        tsvector tsv "GENERATED STORED, GIN"
        text_array allowed_principals "text[], non-empty, GIN"
        text document_type "DEFAULT 'Generic'"
        bool is_current_revision "DEFAULT true"
        text index_profile "NOT NULL"
    }

    retrieval_document_metadata {
        uuid document_id PK "Decision X1 logical ref -> knowledge.documents.id (NO SQL FK, 0006)"
        text source "NOT NULL"
        text title "NOT NULL"
        text document_type "DEFAULT 'Generic'"
        bool is_current_revision "DEFAULT true"
        text_array allowed_principals "text[], non-empty, GIN"
        jsonb metadata "DEFAULT '{}', GIN"
    }

    conversation_conversations {
        uuid id PK
        text owner_principal "NOT NULL (0006)"
        text title "NOT NULL"
        timestamptz updated_at "NOT NULL"
        int version "concurrency token"
    }

    conversation_messages {
        uuid id PK
        uuid conversation_id FK "-> conversation.conversations.id (CASCADE, 0006)"
        text role "NOT NULL (user|assistant)"
        text content "NOT NULL"
        timestamptz created_at "NOT NULL"
    }

    conversation_message_citations {
        uuid id PK
        uuid message_id FK "-> conversation.messages.id (CASCADE, 0006)"
        uuid chunk_id "Logical ref -> retrieval.chunks.id (NO SQL FK)"
        uuid document_id "Logical ref -> knowledge.documents.id (NO SQL FK)"
        jsonb locator "NOT NULL"
        text quote_snippet "NOT NULL"
    }

    workflow_workflow_runs {
        uuid id PK
        uuid conversation_id "Logical ref -> conversation.conversations.id (NO SQL FK, 0009)"
        text requester_principal "NOT NULL"
        uuid_array involved_document_ids "uuid[] logical refs -> knowledge.documents.id (NO SQL FK)"
        text status "Running|WaitingForApproval|Completed|Failed|Cancelled"
        jsonb serialized_agent_state "AF checkpoint JSONB (token-denylisted)"
        int row_version "concurrency token"
    }

    workflow_workflow_steps {
        uuid id PK
        uuid workflow_run_id FK, UK "-> workflow.workflow_runs.id (CASCADE), UNIQUE(workflow_run_id, ordinal)"
        int ordinal UK "CHECK >= 0"
        text step_name "NOT NULL"
        text status "Pending|Running|Completed|Failed|Skipped"
    }

    workflow_approval_requests {
        uuid id PK
        uuid workflow_run_id FK "-> workflow.workflow_runs.id (CASCADE, 0009)"
        text tool_name "NOT NULL"
        text target_resource "NOT NULL"
        uuid_array involved_document_ids "uuid[] logical refs -> knowledge.documents.id (NO SQL FK)"
        text requester_principal "NOT NULL"
        text approver_principal "NULL"
        text executor_principal "NULL"
        text status "Pending|ReconfirmationRequired|DispatchPending|AwaitingReauthorization|Executed|Rejected|Expired|Failed"
        text idempotency_key UK "UNIQUE uq_approval_requests_idempotency_key"
        char_64 payload_hash "char(64) SHA-256 hex"
        timestamptz dispatch_attempted_at "NULL, guards first dispatch past expires_at"
        timestamptz expires_at "NOT NULL"
        int row_version "concurrency token"
    }

    hemou_meta_schemaversions {
        serial schemaversionsid PK
        varchar_255 scriptname "NOT NULL"
        timestamp applied "NOT NULL"
    }

    %% Enforced SQL Foreign Keys (intra-knowledge schema)
    knowledge_blobs ||--o{ knowledge_documents : "SQL FK: blob_hash (NO ACTION)"
    knowledge_revision_groups |o--o{ knowledge_documents : "SQL FK: revision_group_id (SET NULL)"
    knowledge_documents |o--o| knowledge_revision_groups : "SQL FK: current_document_id (SET NULL, DEFERRABLE)"
    knowledge_documents ||--o{ knowledge_extracted_fields : "SQL FK: document_id (CASCADE)"
    knowledge_documents ||--o{ knowledge_review_items : "SQL FK: document_id (CASCADE)"

    %% Enforced SQL Foreign Keys (intra-conversation schema)
    conversation_conversations ||--o{ conversation_messages : "SQL FK: conversation_id (CASCADE)"
    conversation_messages ||--o{ conversation_message_citations : "SQL FK: message_id (CASCADE)"

    %% Enforced SQL Foreign Keys (intra-workflow schema)
    workflow_workflow_runs ||--o{ workflow_workflow_steps : "SQL FK: workflow_run_id (CASCADE)"
    workflow_workflow_runs ||--o{ workflow_approval_requests : "SQL FK: workflow_run_id (CASCADE)"

    %% Logical References (NO SQL FK)
    knowledge_documents |o..o{ knowledge_ingestion_jobs : "Logical Target Ref: target_document_id (SingleDocument, NO FK)"
    knowledge_documents ||..o{ retrieval_chunks : "Decision X1 Logical Ref: document_id (same UoW, NO FK)"
    knowledge_documents ||..o| retrieval_document_metadata : "Decision X1 Logical Ref: document_id (same UoW, NO FK)"
    retrieval_chunks |o..o{ conversation_message_citations : "Logical Citation Ref: chunk_id (ACL-verified, NO FK)"
    knowledge_documents |o..o{ conversation_message_citations : "Logical Citation Ref: document_id (NO FK)"
    conversation_conversations |o..o{ workflow_workflow_runs : "Logical Conversation Ref: conversation_id (NO FK)"
    knowledge_documents }o..o{ workflow_workflow_runs : "Logical Array Ref: involved_document_ids[] (ACL-checked, NO FK)"
    knowledge_documents }o..o{ workflow_approval_requests : "Logical Array Ref: involved_document_ids[] (ACL-checked, NO FK)"
```

> **Note:** `hemou_meta.schemaversions` is a standalone DbUp metadata table with no incoming or outgoing references; `knowledge.ingestion_jobs` has no SQL foreign keys and holds only an optional logical `target_document_id` pointer (`0007`) for `SingleDocument` upload/reprocess jobs.

---

## 2. Per-Schema Detailed ERDs

> **Mermaid Type Notation:** To preserve universal Mermaid `erDiagram` parser compatibility, multi-word or bracketed PostgreSQL types appear as single tokens (`char_64` = `char(64)`, `text_array` = `text[]`, `uuid_array` = `uuid[]`, `double_precision` = `double precision`, `varchar_255` = `varchar(255)`). Exact PostgreSQL DDL types appear in the column comments and Section 3 tables.

### 2.1 `knowledge` Schema (`Knowledge` Bounded Context)

Owns durable document ingestion, content-addressed blob metadata, layered classification & extraction, revision grouping, human review queue items, and background ingestion jobs. Written via EF Core (`HemouWriteDbContext`) and read via Dapper.

```mermaid
erDiagram
    blobs {
        char_64 hash PK "char(64), CHECK ~ '^[0-9a-f]{64}$'"
        bigint size_bytes "NOT NULL, CHECK >= 0"
        text mime_type "NOT NULL"
        int reference_count "NOT NULL, CHECK >= 0"
        timestamptz created_at "NOT NULL, DEFAULT now()"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    documents {
        uuid id PK "NOT NULL"
        text source UK "NOT NULL, UNIQUE(source, external_id)"
        text external_id UK "NOT NULL, UNIQUE(source, external_id)"
        text title "NOT NULL"
        text file_name "NOT NULL"
        text extension "NOT NULL"
        text declared_mime_type "NOT NULL"
        text detected_mime_type "NOT NULL"
        bigint size_bytes "NOT NULL, CHECK >= 0"
        char_64 blob_hash FK "char(64) NOT NULL -> blobs(hash)"
        char_64 content_hash "char(64) NOT NULL"
        text level "NOT NULL (L0|L1|L2|L3)"
        text status "NOT NULL (DocumentStatus)"
        text document_type "NOT NULL, DEFAULT 'Generic'"
        jsonb metadata "NOT NULL, DEFAULT '{}', GIN"
        text parser_name "NULL"
        text parser_version "NULL"
        double_precision classification_confidence "NULL, CHECK 0.0..1.0 (0003)"
        text classification_method "NULL (0003)"
        text classifier_version "NULL (0003)"
        text extractor_version "NULL (0001/0003)"
        uuid revision_group_id FK "NULL -> revision_groups(id) SET NULL (0003)"
        text revision_label "NULL (0003)"
        bool is_current_revision "NOT NULL, DEFAULT true, EXCLUDE GiST (0003/0005)"
        jsonb warnings "NOT NULL, DEFAULT '[]'"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0"
        bool acl_overridden "NOT NULL, DEFAULT false (0008)"
        text acl_overridden_by "NULL (0008)"
        timestamptz acl_overridden_at "NULL (0008)"
        text embedding_model "NULL"
        text index_profile "NULL"
        bool is_outdated "NOT NULL, DEFAULT false (0001/0003)"
        text error_message "NULL"
        timestamptz created_at "NOT NULL, DEFAULT now()"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
        int version "NOT NULL, DEFAULT 1 (concurrency token)"
    }

    revision_groups {
        uuid id PK "NOT NULL (0003)"
        text identity_key UK "NOT NULL, UNIQUE"
        text document_type "NOT NULL"
        uuid current_document_id FK "NULL -> documents(id) SET NULL DEFERRABLE"
        timestamptz created_at "NOT NULL, DEFAULT now()"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
        int version "NOT NULL, DEFAULT 1 (concurrency token)"
    }

    extracted_fields {
        uuid id PK "NOT NULL (0003)"
        uuid document_id FK, UK "NOT NULL -> documents(id) CASCADE, UNIQUE(document_id, field_name)"
        text field_name UK "NOT NULL, UNIQUE(document_id, field_name)"
        text value "NOT NULL"
        text normalized_value "NULL"
        double_precision confidence "NOT NULL, CHECK 0.0..1.0"
        text method "NOT NULL (ExtractionMethod)"
        int page "NOT NULL, CHECK >= 1"
        double_precision page_width_pdf_units "NULL (0005), CHECK > 0"
        double_precision page_height_pdf_units "NULL (0005), CHECK > 0"
        jsonb bbox "NULL (0005)"
        bool is_personal_data "NOT NULL, DEFAULT false"
        bool is_human_corrected "NOT NULL, DEFAULT false"
        text corrected_by "NULL"
        timestamptz corrected_at "NULL"
        int version "NOT NULL, DEFAULT 1 (concurrency token)"
        text extractor_version "NOT NULL"
        timestamptz created_at "NOT NULL, DEFAULT now()"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    review_items {
        uuid id PK "NOT NULL (0003)"
        uuid document_id FK "NOT NULL -> documents(id) CASCADE"
        text field_name "NULL, part of pending dedup unique index (0004)"
        text reason "NOT NULL, part of pending dedup unique index (0004)"
        text status "NOT NULL, CHECK Pending|Accepted|Corrected|Rejected"
        text reviewer "NULL"
        text decision "NULL, CHECK Accept|Correct|Reject"
        text decision_note "NULL"
        text corrected_value "NULL"
        timestamptz created_at "NOT NULL, DEFAULT now()"
        timestamptz resolved_at "NULL"
        int version "NOT NULL, DEFAULT 1 (concurrency token)"
    }

    ingestion_jobs {
        uuid id PK "NOT NULL"
        text source "NOT NULL, partial unique while Queued|Running & kind <> SingleDocument (0007)"
        text kind "NOT NULL (IngestionJobKind: Full|Incremental|Reindex|SingleDocument)"
        text status "NOT NULL (IngestionJobStatus)"
        int discovered "NOT NULL, DEFAULT 0, CHECK >= 0"
        int processed "NOT NULL, DEFAULT 0, CHECK >= 0"
        int skipped "NOT NULL, DEFAULT 0, CHECK >= 0"
        int failed "NOT NULL, DEFAULT 0, CHECK >= 0"
        int deleted "NOT NULL, DEFAULT 0, CHECK >= 0"
        int embedding_calls "NOT NULL, DEFAULT 0, CHECK >= 0"
        timestamptz requested_at "NOT NULL, DEFAULT now()"
        timestamptz started_at "NULL"
        timestamptz heartbeat_at "NULL"
        timestamptz completed_at "NULL"
        text claimed_by "NULL"
        uuid lease_token "NULL (0002 fencing token)"
        text error_message "NULL"
        text created_by "NULL (0007 uploader/requester subject)"
        uuid target_document_id "NULL, logical ref -> documents(id) (NO SQL FK, 0007)"
        int version "NOT NULL, DEFAULT 1 (concurrency token)"
    }

    blobs ||--o{ documents : "blob_hash -> hash (ON DELETE NO ACTION)"
    revision_groups |o--o{ documents : "revision_group_id -> id (ON DELETE SET NULL)"
    documents |o--o| revision_groups : "current_document_id -> id (ON DELETE SET NULL, DEFERRABLE)"
    documents ||--o{ extracted_fields : "document_id -> id (ON DELETE CASCADE)"
    documents ||--o{ review_items : "document_id -> id (ON DELETE CASCADE)"
    documents |o..o{ ingestion_jobs : "target_document_id -> id (SingleDocument logical ref, NO FK)"
```

### 2.2 `retrieval` Schema (`Retrieval` Bounded Context)

Owns denormalized search/retrieval projections (`chunks` and `document_metadata`). Intentionally **unmapped** in `HemouWriteDbContext`; written inside the caller's UoW transaction via `PostgresRetrievalProjectionWriter` (`NpgsqlCommand` on shared `IDbSession`) and read via `PostgresRetrievalChunkReader`, `PostgresHybridSearchReadStore`, `PostgresMetadataQueryReadStore`, and `PostgresChunkAclVerifier` with zero joins into `knowledge.*`.

```mermaid
erDiagram
    chunks {
        uuid id PK "NOT NULL"
        uuid document_id UK "NOT NULL, Decision X1 logical ref -> knowledge.documents.id (NO FK), UNIQUE(document_id, ordinal)"
        int ordinal UK "NOT NULL, UNIQUE(document_id, ordinal)"
        text content "NOT NULL"
        jsonb locator "NOT NULL (page/line/section/char/bbox)"
        vector embedding "NULL, unfixed pgvector (atttypmod=-1), partial HNSW ix_retrieval_chunks_docs_hnsw (0006)"
        text embedding_model "NOT NULL"
        regconfig fts_config "NOT NULL, DEFAULT 'english'"
        tsvector tsv "GENERATED ALWAYS AS (to_tsvector(fts_config, content)) STORED, GIN"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0, GIN"
        text document_type "NOT NULL, DEFAULT 'Generic' (0001/0003)"
        bool is_current_revision "NOT NULL, DEFAULT true (0001/0003)"
        text index_profile "NOT NULL"
        int token_count "NOT NULL, CHECK >= 0"
        timestamptz created_at "NOT NULL, DEFAULT now()"
    }

    document_metadata {
        uuid document_id PK "NOT NULL, Decision X1 logical ref -> knowledge.documents.id (NO FK, 0006)"
        text source "NOT NULL, btree"
        text title "NOT NULL"
        text document_type "NOT NULL, DEFAULT 'Generic', btree(document_type, is_current_revision)"
        text revision_label "NULL"
        bool is_current_revision "NOT NULL, DEFAULT true, btree(document_type, is_current_revision)"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0, GIN"
        jsonb metadata "NOT NULL, DEFAULT '{}', GIN"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    document_metadata |o..o{ chunks : "Logical join on document_id (same UoW, NO SQL FK)"
```

### 2.3 `conversation` Schema (`Conversation` Bounded Context)

Owns multi-turn chat conversations, ordered messages, and persisted inline citation snapshots (`0006`). `conversations` and `messages` are mapped in `HemouWriteDbContext` (`ConversationEntityConfiguration`, `MessageEntityConfiguration`); `message_citations` is written/hydrated via `EfConversationRepository` (`NpgsqlCommand` on shared `IDbSession`) and read via `DapperConversationReadStore` with live ACL re-verification through `IChunkAclVerifier`.

```mermaid
erDiagram
    conversations {
        uuid id PK "NOT NULL (0006)"
        text owner_principal "NOT NULL, btree(owner_principal, updated_at DESC)"
        text title "NOT NULL"
        timestamptz created_at "NOT NULL, DEFAULT now()"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
        int version "NOT NULL, DEFAULT 1 (concurrency token)"
    }

    messages {
        uuid id PK "NOT NULL (0006)"
        uuid conversation_id FK "NOT NULL -> conversations(id) CASCADE, btree(conversation_id, created_at)"
        text role "NOT NULL (user|assistant)"
        text content "NOT NULL"
        timestamptz created_at "NOT NULL, DEFAULT now()"
    }

    message_citations {
        uuid id PK "NOT NULL (0006)"
        uuid message_id FK "NOT NULL -> messages(id) CASCADE, btree(message_id)"
        uuid chunk_id "NOT NULL, logical ref -> retrieval.chunks.id (ACL-verified, NO FK)"
        uuid document_id "NOT NULL, logical ref -> knowledge.documents.id (NO FK)"
        jsonb locator "NOT NULL (StoredCitationLocator: title/docNumber/revision/clause/page/bbox)"
        text quote_snippet "NOT NULL"
    }

    conversations ||--o{ messages : "conversation_id -> id (ON DELETE CASCADE)"
    messages ||--o{ message_citations : "message_id -> id (ON DELETE CASCADE)"
```

### 2.4 `workflow` Schema (`Workflow` Bounded Context)

Owns Agent Framework workflow runs, ordered execution steps, and human-in-the-loop write-tool approval gates (`0009`). All 3 tables are mapped in `HemouWriteDbContext` (`WorkflowRunEntityConfiguration`, `WorkflowStepEntityConfiguration`, `ApprovalRequestEntityConfiguration`), with atomic claim updates via `EfApprovalRequestRepository.TryClaimAsync` (`NpgsqlCommand`) and ACL-filtered read queries via `DapperApprovalReadStore`.

```mermaid
erDiagram
    workflow_runs {
        uuid id PK "NOT NULL (0009)"
        uuid conversation_id "NOT NULL, logical ref -> conversation.conversations.id (NO FK), btree"
        text requester_principal "NOT NULL"
        uuid_array involved_document_ids "uuid[] NOT NULL, DEFAULT '{}', logical refs -> knowledge.documents.id (NO FK)"
        text status "NOT NULL, CHECK Running|WaitingForApproval|Completed|Failed|Cancelled"
        jsonb serialized_agent_state "NOT NULL, DEFAULT '{}' (AF JSON checkpoint, token-denylisted)"
        timestamptz created_at "NOT NULL, DEFAULT now()"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
        int row_version "integer NOT NULL, DEFAULT 1 (concurrency token)"
    }

    workflow_steps {
        uuid id PK "NOT NULL (0009)"
        uuid workflow_run_id FK, UK "NOT NULL -> workflow_runs(id) CASCADE, UNIQUE(workflow_run_id, ordinal), btree"
        int ordinal UK "integer NOT NULL, CHECK >= 0, UNIQUE(workflow_run_id, ordinal)"
        text step_name "NOT NULL"
        text status "NOT NULL, CHECK Pending|Running|Completed|Failed|Skipped"
        jsonb summary_json "NOT NULL, DEFAULT '{}'"
        timestamptz created_at "NOT NULL, DEFAULT now()"
    }

    approval_requests {
        uuid id PK "NOT NULL (0009)"
        uuid workflow_run_id FK "NOT NULL -> workflow_runs(id) CASCADE, btree"
        text tool_name "NOT NULL"
        text target_resource "NOT NULL"
        text target_version_etag "NULL (ActionDiff.TargetVersionETag)"
        jsonb before_state "NOT NULL, DEFAULT '{}' (ActionDiff.BeforeStateJson)"
        jsonb after_state "NOT NULL, DEFAULT '{}' (ActionDiff.AfterStateJson)"
        jsonb final_validated_args "NOT NULL, DEFAULT '{}' (ActionDiff.FinalValidatedArgsJson)"
        jsonb edited_args "NULL"
        uuid_array involved_document_ids "uuid[] NOT NULL, DEFAULT '{}', logical refs -> knowledge.documents.id (NO FK)"
        text requester_principal "NOT NULL"
        text approver_principal "NULL"
        text executor_principal "NULL"
        text status "NOT NULL, CHECK Pending|ReconfirmationRequired|DispatchPending|AwaitingReauthorization|Executed|Rejected|Expired|Failed, btree(status, expires_at)"
        text idempotency_key UK "NOT NULL, UNIQUE uq_approval_requests_idempotency_key"
        char_64 payload_hash "char(64) NOT NULL (SHA-256 canonical payload hash)"
        timestamptz execution_intent_recorded_at "NULL"
        timestamptz dispatch_attempted_at "NULL (prevents first dispatch after expires_at; allows reconciliation)"
        timestamptz expires_at "NOT NULL, btree(status, expires_at)"
        timestamptz decided_at "NULL"
        timestamptz executed_at "NULL"
        text decision_note "NULL"
        timestamptz created_at "NOT NULL, DEFAULT now()"
        int row_version "integer NOT NULL, DEFAULT 1 (concurrency token)"
    }

    workflow_runs ||--o{ workflow_steps : "workflow_run_id -> id (ON DELETE CASCADE)"
    workflow_runs ||--o{ approval_requests : "workflow_run_id -> id (ON DELETE CASCADE)"
```

### 2.5 `hemou_meta` Schema (Infrastructure / DbUp Migration Journal)

Schema created by `DbMigrationRunner.RunMigrations()` prior to `DeployChanges.To.PostgresqlDatabase(...).JournalToPostgresqlTable("hemou_meta", "schemaversions")`. Records every applied embedded SQL script (`WithTransactionPerScript()`).

```mermaid
erDiagram
    schemaversions {
        serial schemaversionsid PK "int4 NOT NULL, DbUp auto-increment PK"
        varchar_255 scriptname "varchar(255) NOT NULL, embedded migration resource name"
        timestamp applied "timestamp NOT NULL, execution timestamp"
    }
```

---

## 3. Complete Schema Reference Tables

### 3.1 Table Catalog, Ownership, Constraints & Indexes

| Schema.Table | Bounded Context | Aggregate / Projection Owner | Primary Key | Foreign Keys & Logical Refs | Unique / Check / Exclusion Constraints | Active Indexes (excl. PK & `UNIQUE` backing) | Migrations |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **`knowledge.blobs`** | Knowledge | `StoredBlob` (Aggregate Root) | `hash` (`char(64)`) | *(referenced by `knowledge.documents.blob_hash`)* | `CHECK (hash ~ '^[0-9a-f]{64}$')`<br>`CHECK (size_bytes >= 0)`<br>`CHECK (reference_count >= 0)` | *(PK only)* | `0001` |
| **`knowledge.documents`** | Knowledge | `Document` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `blob_hash` → `knowledge.blobs(hash)` (`NO ACTION`)<br>**SQL FK:** `revision_group_id` → `knowledge.revision_groups(id)` (`ON DELETE SET NULL`) | `UNIQUE (source, external_id)`<br>`CHECK (size_bytes >= 0)`<br>`CHECK (cardinality(allowed_principals) > 0)`<br>`CHECK (classification_confidence IS NULL OR (classification_confidence >= 0.0 AND classification_confidence <= 1.0))`<br>**`EXCLUDE` (`0005`):** `ex_documents_single_current` `EXCLUDE USING gist (revision_group_id WITH =) WHERE (is_current_revision AND revision_group_id IS NOT NULL) DEFERRABLE INITIALLY DEFERRED` | `ix_knowledge_documents_metadata_gin` (`GIN (metadata)`, `0001`)<br>`ix_knowledge_documents_revision_group_id` (`btree (revision_group_id)`, `0003`)<br>`ix_knowledge_documents_type_current` (`btree (document_type, is_current_revision)`, `0003`)<br>*(GiST index backs `ex_documents_single_current`; `ux_knowledge_documents_current_revision` from `0004` was dropped in `0005`)* | `0001`, `0003`, `0004`, `0005`, `0008` |
| **`knowledge.revision_groups`** | Knowledge | `RevisionGroup` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `current_document_id` → `knowledge.documents(id)` (`ON DELETE SET NULL DEFERRABLE INITIALLY DEFERRED`) | `UNIQUE (identity_key)` | *(PK + `UNIQUE (identity_key)`)* | `0003` |
| **`knowledge.extracted_fields`** | Knowledge | `ExtractedField` (Child Entity of `Document`) | `id` (`uuid`) | **SQL FK:** `document_id` → `knowledge.documents(id)` (`ON DELETE CASCADE`) | `UNIQUE (document_id, field_name)`<br>`CHECK (confidence >= 0.0 AND confidence <= 1.0)`<br>`CHECK (page >= 1)`<br>`CHECK (page_width_pdf_units > 0)` *(nullable since `0005`)*<br>`CHECK (page_height_pdf_units > 0)` *(nullable since `0005`)* | `ix_knowledge_extracted_fields_document_id` (`btree (document_id)`, `0003`) | `0003`, `0005` |
| **`knowledge.review_items`** | Knowledge | `ReviewItem` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `document_id` → `knowledge.documents(id)` (`ON DELETE CASCADE`) | `CHECK (status IN ('Pending', 'Accepted', 'Corrected', 'Rejected'))`<br>`CHECK (decision IS NULL OR decision IN ('Accept', 'Correct', 'Reject'))` | `ix_knowledge_review_items_status_created_at` (`btree (status, created_at)`, `0003`)<br>`ix_knowledge_review_items_document_id` (`btree (document_id)`, `0003`)<br>`ux_knowledge_review_items_pending_dedup` (partial unique `btree (document_id, COALESCE(field_name, ''), reason) WHERE status = 'Pending'`, `0004`) | `0003`, `0004` |
| **`knowledge.ingestion_jobs`** | Knowledge | `IngestionJob` (Aggregate Root) | `id` (`uuid`) | **Logical Ref (NO SQL FK):** `target_document_id` → `knowledge.documents(id)` (`0007`, nullable for `SingleDocument` jobs) | `CHECK (discovered >= 0)`<br>`CHECK (processed >= 0)`<br>`CHECK (skipped >= 0)`<br>`CHECK (failed >= 0)`<br>`CHECK (deleted >= 0)`<br>`CHECK (embedding_calls >= 0)` | `ux_knowledge_ingestion_jobs_active_source` (partial unique `btree (source) WHERE status IN ('Queued', 'Running') AND kind <> 'SingleDocument'`, `0001` redefined in `0007`)<br>`ix_knowledge_ingestion_jobs_status_requested_at` (`btree (status, requested_at)`, `0001`) | `0001`, `0002`, `0007` |
| **`retrieval.chunks`** | Retrieval | `ChunkProjection` (Read/Search Projection) | `id` (`uuid`) | **Decision X1 Logical Ref (NO SQL FK):** `document_id` → `knowledge.documents(id)` | `UNIQUE (document_id, ordinal)`<br>`CHECK (cardinality(allowed_principals) > 0)`<br>`CHECK (token_count >= 0)`<br>**Generated Column:** `tsv tsvector GENERATED ALWAYS AS (to_tsvector(fts_config, content)) STORED` | `ix_retrieval_chunks_document_id` (`btree (document_id)`, `0001`)<br>`ix_retrieval_chunks_tsv_gin` (`GIN (tsv)`, `0001`)<br>`ix_retrieval_chunks_allowed_principals_gin` (`GIN (allowed_principals)`, `0001`)<br>`ix_retrieval_chunks_document_type_current` (`btree (document_type, is_current_revision)`, `0003`)<br>`ix_retrieval_chunks_docs_hnsw` (partial expression `HNSW ((embedding::vector(1024)) vector_cosine_ops) WHERE index_profile = 'docs' AND vector_dims(embedding) = 1024`, `0006`) | `0001`, `0003`, `0006` |
| **`retrieval.document_metadata`** | Retrieval | `DocumentMetadataProjection` (Read/Search Projection) | `document_id` (`uuid`) | **Decision X1 Logical Ref (NO SQL FK):** `document_id` → `knowledge.documents(id)` | `CHECK (cardinality(allowed_principals) > 0)` | `ix_retrieval_document_metadata_gin` (`GIN (metadata)`, `0006`)<br>`ix_retrieval_document_metadata_allowed_principals_gin` (`GIN (allowed_principals)`, `0006`)<br>`ix_retrieval_document_metadata_type_current` (`btree (document_type, is_current_revision)`, `0006`)<br>`ix_retrieval_document_metadata_source` (`btree (source)`, `0006`) | `0006` |
| **`conversation.conversations`** | Conversation | `Conversation` (Aggregate Root) | `id` (`uuid`) | *(none)* | *(PK only)* | `ix_conversation_conversations_owner_updated` (`btree (owner_principal, updated_at DESC)`, `0006`) | `0006` |
| **`conversation.messages`** | Conversation | `Message` (Child Entity of `Conversation`) | `id` (`uuid`) | **SQL FK:** `conversation_id` → `conversation.conversations(id)` (`ON DELETE CASCADE`) | *(PK only)* | `ix_conversation_messages_conversation_created` (`btree (conversation_id, created_at)`, `0006`) | `0006` |
| **`conversation.message_citations`** | Conversation | `Citation` (Value Object persisted under `Message`) | `id` (`uuid`) | **SQL FK:** `message_id` → `conversation.messages(id)` (`ON DELETE CASCADE`)<br>**Logical Ref (NO SQL FK):** `chunk_id` → `retrieval.chunks(id)`<br>**Logical Ref (NO SQL FK):** `document_id` → `knowledge.documents(id)` | *(PK only)* | `ix_conversation_message_citations_message_id` (`btree (message_id)`, `0006`) | `0006` |
| **`workflow.workflow_runs`** | Workflow | `WorkflowRun` (Aggregate Root) | `id` (`uuid`) | **Logical Ref (NO SQL FK):** `conversation_id` → `conversation.conversations(id)`<br>**Logical Array Ref (NO SQL FK):** `involved_document_ids[]` → `knowledge.documents(id)` | `CHECK (status IN ('Running', 'WaitingForApproval', 'Completed', 'Failed', 'Cancelled'))` | `ix_workflow_runs_conversation_id` (`btree (conversation_id)`, `0009`) | `0009` |
| **`workflow.workflow_steps`** | Workflow | `WorkflowStep` (Child Entity of `WorkflowRun`) | `id` (`uuid`) | **SQL FK:** `workflow_run_id` → `workflow.workflow_runs(id)` (`ON DELETE CASCADE`) | `UNIQUE (workflow_run_id, ordinal)`<br>`CHECK (ordinal >= 0)`<br>`CHECK (status IN ('Pending', 'Running', 'Completed', 'Failed', 'Skipped'))` | `ix_workflow_steps_workflow_run_id` (`btree (workflow_run_id)`, `0009`) | `0009` |
| **`workflow.approval_requests`** | Workflow | `ApprovalRequest` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `workflow_run_id` → `workflow.workflow_runs(id)` (`ON DELETE CASCADE`)<br>**Logical Array Ref (NO SQL FK):** `involved_document_ids[]` → `knowledge.documents(id)` | `CONSTRAINT uq_approval_requests_idempotency_key UNIQUE (idempotency_key)`<br>`CHECK (status IN ('Pending', 'ReconfirmationRequired', 'DispatchPending', 'AwaitingReauthorization', 'Executed', 'Rejected', 'Expired', 'Failed'))` | `ix_workflow_approval_requests_workflow_run_id` (`btree (workflow_run_id)`, `0009`)<br>`ix_workflow_approval_requests_status_expires_at` (`btree (status, expires_at)`, `0009`) | `0009` |
| **`hemou_meta.schemaversions`** | Infrastructure (DbUp) | DbUp PostgreSQL Journal | `schemaversionsid` (`serial`) | *(none)* | `NOT NULL` on `scriptname`, `applied` | *(PK only)* | `DbMigrationRunner.cs` |

### 3.2 Relationship Matrix (Enforced SQL FKs vs. Logical Cross-Context References)

| Child Table.Column | Parent Table.Column | Enforcement | Delete Rule / Deferrability / Sync Semantics | Migration |
| :--- | :--- | :--- | :--- | :---: |
| `knowledge.documents.blob_hash` | `knowledge.blobs.hash` | Enforced SQL FK | `ON DELETE NO ACTION` | `0001` |
| `knowledge.documents.revision_group_id` | `knowledge.revision_groups.id` | Enforced SQL FK | `ON DELETE SET NULL` | `0003` |
| `knowledge.revision_groups.current_document_id` | `knowledge.documents.id` | Enforced SQL FK | `ON DELETE SET NULL DEFERRABLE INITIALLY DEFERRED` | `0003` |
| `knowledge.extracted_fields.document_id` | `knowledge.documents.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0003` |
| `knowledge.review_items.document_id` | `knowledge.documents.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0003` |
| `conversation.messages.conversation_id` | `conversation.conversations.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0006` |
| `conversation.message_citations.message_id` | `conversation.messages.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0006` |
| `workflow.workflow_steps.workflow_run_id` | `workflow.workflow_runs.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0009` |
| `workflow.approval_requests.workflow_run_id` | `workflow.workflow_runs.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0009` |
| `knowledge.ingestion_jobs.target_document_id` | `knowledge.documents.id` | **Logical Target Ref (NO SQL FK)** | Nullable pointer for `SingleDocument` upload/reprocess jobs; no FK so job history survives document deletion | `0007` |
| `retrieval.chunks.document_id` | `knowledge.documents.id` | **Decision X1 Logical Ref (NO SQL FK)** | Explicit `DELETE FROM retrieval.chunks WHERE document_id = @document_id` inside same UoW (`PostgresRetrievalProjectionWriter`) | `0001` |
| `retrieval.document_metadata.document_id` | `knowledge.documents.id` | **Decision X1 Logical Ref (NO SQL FK)** | Explicit `INSERT ... ON CONFLICT (document_id) DO UPDATE` / `DELETE` inside same UoW (`PostgresRetrievalProjectionWriter`); one-time idempotent backfill in `0006` | `0006` |
| `conversation.message_citations.chunk_id` | `retrieval.chunks.id` | **Logical Citation Ref (NO SQL FK)** | Verified via `IChunkAclVerifier` on every history read and prompt assembly; no FK so re-indexing/deletion never breaks historical transcripts | `0006` |
| `conversation.message_citations.document_id` | `knowledge.documents.id` | **Logical Citation Ref (NO SQL FK)** | Cross-context snapshot pointer paired with `locator` JSONB and `quote_snippet`; no cross-schema FK | `0006` |
| `workflow.workflow_runs.conversation_id` | `conversation.conversations.id` | **Logical Conversation Ref (NO SQL FK)** | Links a workflow run back to its initiating chat conversation without cross-schema coupling | `0009` |
| `workflow.workflow_runs.involved_document_ids[]` | `knowledge.documents.id` | **Logical Array Ref (NO SQL FK)** | Array of grounded document IDs re-checked via `IDocumentAclChecker` on workflow/approval read surfaces (`DapperApprovalReadStore`) | `0009` |
| `workflow.approval_requests.involved_document_ids[]` | `knowledge.documents.id` | **Logical Array Ref (NO SQL FK)** | Copied onto each approval gate so `DecideApprovalHandler`, `DapperApprovalReadStore`, and SSE stream replay enforce document ACLs without cross-schema joins | `0009` |

---

## 4. Bounded-Context Isolation, Concurrency Locks & HNSW Indexing

### 4.1 Bounded-Context Isolation & Decision X1 Same-UoW Synchronization
- **Zero Cross-Schema Foreign Keys:** Neither `retrieval.chunks.document_id`, `retrieval.document_metadata.document_id`, `conversation.message_citations.{chunk_id, document_id}`, `workflow.workflow_runs.{conversation_id, involved_document_ids}`, nor `workflow.approval_requests.involved_document_ids` carries a cross-schema SQL foreign key (Decision A-12 / Decision X1 / [ADR-0007](../adr/0007-hybrid-retrieval-and-cited-answers.md) / [ADR-0009](../adr/0009-agent-framework-workflows-and-approval-gates.md)). This keeps `Knowledge`, `Retrieval`, `Conversation`, and `Workflow` independently evolvable and enforceable by `Hemou.Architecture.Tests` (`PersistenceSchemaConventionTests`).
- **Single-Transaction Atomicity (`EfCoreUnitOfWork` + `IDbSession`):** Knowledge writes (EF Core `HemouWriteDbContext`) and Retrieval projection updates (`IRetrievalProjectionWriter` → `PostgresRetrievalProjectionWriter` using raw `NpgsqlCommand`) execute on the same `NpgsqlConnection` and `NpgsqlTransaction`. Any failure rolls back both schemas atomically.
- **Denormalized Filter Projections (`retrieval.chunks` + `retrieval.document_metadata`):** `allowed_principals` (`text[]`, non-empty deny-by-default), `document_type` (`DEFAULT 'Generic'`), and `is_current_revision` (`DEFAULT true`) are mirrored onto both `retrieval.chunks` and `retrieval.document_metadata` (with `source`, `title`, `revision_label`, and GIN-indexed `metadata` JSONB on `document_metadata`). Hybrid search (`PostgresHybridSearchReadStore`), structured metadata queries (`PostgresMetadataQueryReadStore`), and citation ACL checks (`PostgresChunkAclVerifier`) read strictly from `retrieval.*` without joining `knowledge.documents`.
- **Replace-by-Delete & Upsert Semantics:** `PostgresRetrievalProjectionWriter.ReplaceDocumentChunksAsync` performs `DELETE FROM retrieval.chunks WHERE document_id = @document_id` followed by inserting the full new chunk set (A-30); `UpsertDocumentMetadataAsync` uses `INSERT ... ON CONFLICT (document_id) DO UPDATE`; `UpdateDocumentAclAsync` and `UpdateRevisionStatusAsync` update **both** `retrieval.chunks` and `retrieval.document_metadata` inside the same transaction.
- **Live Citation ACL Re-Verification (`conversation.message_citations`):** Historical citations retain their `chunk_id`, `document_id`, `locator` JSONB (`StoredCitationLocator`), and `quote_snippet` without SQL FKs to `retrieval`/`knowledge`. On every `GetConversationQuery` and `StreamChatReplyHandler` history assembly, `PostgresChunkAclVerifier` checks `c.allowed_principals && @principals` and `(m.document_id IS NULL OR m.allowed_principals && @principals)` across `retrieval.chunks LEFT JOIN retrieval.document_metadata`, redacting revoked citations and assistant turns.

### 4.2 Concurrency Locks, Fencing Tokens & Deferrable Constraints
- **Revision Identity Advisory Locks (`EfRevisionGroupRepository`):** To prevent `40P01` deadlocks when concurrent ingestion or review-decision transactions touch sibling revisions (or move a document between revision groups), `AcquireIdentityLockAsync` acquires transaction-scoped PostgreSQL advisory locks:
  ```sql
  SELECT pg_advisory_xact_lock(hashtextextended(@identityKey, 0));
  ```
  Keys (old and candidate identity keys) are acquired in **sorted ordinal order** before any `knowledge.documents` or `retrieval.*` write, and held until UoW commit/rollback ([ADR-0006](../adr/0006-layered-document-intelligence.md)).
- **Deferrable Exclusion Constraint (`0005`):** Migration `0004` initially enforced at-most-one current revision per group via a non-deferrable partial unique index (`ux_knowledge_documents_current_revision`), which could fail mid-transaction when EF Core issued `UPDATE` statements in an order that temporarily marked two siblings `is_current_revision = true` before demoting the old revision. Migration `0005` enables `btree_gist`, drops `ux_knowledge_documents_current_revision`, and replaces it with `ex_documents_single_current` (`EXCLUDE USING gist (revision_group_id WITH =) WHERE (is_current_revision AND revision_group_id IS NOT NULL) DEFERRABLE INITIALLY DEFERRED`), verified at `COMMIT`. Likewise, `knowledge.revision_groups.current_document_id` uses `DEFERRABLE INITIALLY DEFERRED` to break the circular FK cycle with `knowledge.documents.revision_group_id`.
- **Durable Queue Claiming & `lease_token` Fencing (`EfIngestionJobRepository`):** Workers claim queued jobs (or reclaim stale `Running` jobs whose `heartbeat_at < @staleCutoff`) using `SELECT ... FROM knowledge.ingestion_jobs ... ORDER BY requested_at FOR UPDATE SKIP LOCKED LIMIT 1` ([ADR-0005](../adr/0005-postgres-skip-locked-queue.md)). Claiming stamps a fresh `lease_token` (`uuid`, added in `0002`). Every subsequent lease renewal, transaction verification, progress counter increment, completion, and failure `UPDATE` fences on `WHERE id = @jobId AND lease_token = @leaseToken AND status = 'Running'` to prevent split-brain writes from stale workers. Partial unique index `ux_knowledge_ingestion_jobs_active_source` (redefined in `0007` with `WHERE status IN ('Queued', 'Running') AND kind <> 'SingleDocument'`) guarantees at most one active bulk sync job per `source` while allowing concurrent `SingleDocument` upload and reprocess jobs.
- **Explicit Document ACL Override Audit Metadata (`0008`):** Under [ADR-0008](../adr/0008-oidc-jwt-passthrough-and-rbac.md), `Admin` does not bypass document ACLs on content reads (`404 Not Found`); explicit ACL updates record `acl_overridden`, `acl_overridden_by`, and `acl_overridden_at` on `knowledge.documents` and atomically mirror `allowed_principals` into `retrieval.chunks` and `retrieval.document_metadata` under Decision X1.
- **Atomic Approval Claim, Durable Execution Intent & Crash Recovery (`EfApprovalRequestRepository` / `0009`):** Before dispatching any write tool to `MockInternalApi`, `EfApprovalRequestRepository.TryClaimAsync` executes an atomic CAS `UPDATE workflow.approval_requests SET status = 'DispatchPending', approver_principal = ..., execution_intent_recorded_at = ..., row_version = @new_row_version WHERE id = @id AND status IN ('Pending', 'ReconfirmationRequired', 'AwaitingReauthorization') AND row_version = @expected_row_version AND payload_hash = @payload_hash` (`409` on concurrent race or stale payload). `dispatch_attempted_at` records first outbound dispatch so an expired request can never perform a first dispatch past `expires_at` while still permitting outcome reconciliation on crash recovery (`WorkflowStartupRecoveryHostedService`). Unique constraint `uq_approval_requests_idempotency_key` guarantees globally unique idempotency keys per approval request; `ix_workflow_approval_requests_status_expires_at` accelerates expiry sweeps (`ApprovalExpirySweepService`) and recovery scans ([ADR-0009](../adr/0009-agent-framework-workflows-and-approval-gates.md)).
- **Blob Garbage Collection Locking (`BlobGarbageCollector`):** Orphans are swept in batches using `SELECT ... FROM knowledge.blobs WHERE reference_count = 0 ORDER BY updated_at LIMIT @batchSize FOR UPDATE SKIP LOCKED` before deleting rows and removing bytes from object/file storage post-commit.
- **Optimistic Concurrency Tokens:** All 8 mutable aggregate/entity tables carry integer concurrency tokens mapped via `.IsConcurrencyToken()` in EF Core — `version int NOT NULL DEFAULT 1` on `knowledge.{documents, revision_groups, extracted_fields, review_items, ingestion_jobs}` and `conversation.conversations`, and `row_version integer NOT NULL DEFAULT 1` on `workflow.{workflow_runs, approval_requests}` (`knowledge.blobs` relies on `FOR UPDATE SKIP LOCKED`; `conversation.{messages, message_citations}` and `workflow.workflow_steps` are append-only child records under their parent aggregate roots).

### 4.3 Profile-Scoped Partial Expression HNSW Indexing (`0006`) & Iterative Scan
- `retrieval.chunks.embedding` remains **unfixed-dimension `vector`** (`atttypmod = -1`, verified by `ChunksEmbeddingColumn_HasNoFixedDimension_AndAcceptsDifferentVectorLengths`) so multiple index profiles (`docs` now, `code` in M8, `api_specs` in M9) with different embedding dimensions can coexist in one table.
- Migration `0006` introduces Hemou's first ANN index — a **partial expression HNSW index** scoped strictly to the 1024-dimension `docs` profile:
  ```sql
  CREATE INDEX IF NOT EXISTS ix_retrieval_chunks_docs_hnsw
      ON retrieval.chunks USING hnsw ((embedding::vector(1024)) vector_cosine_ops)
      WHERE index_profile = 'docs' AND vector_dims(embedding) = 1024;
  ```
- **SQL ACL Pre-Filtering + Iterative Scan + Exact Fallback:** `PostgresHybridSearchReadStore` enforces `allowed_principals && @principals` in SQL **before** ranking, runs transaction-local `SET LOCAL hnsw.iterative_scan = strict_order` (with bounded `hnsw.ef_search` and `hnsw.max_scan_tuples`), and automatically retries with `SET LOCAL enable_indexscan = off; SET LOCAL enable_bitmapscan = off;` (exact ACL-filtered vector scan) if selective ACLs exhaust the iterative scan budget before reaching `CandidateLimit` ([ADR-0007](../adr/0007-hybrid-retrieval-and-cited-answers.md)).
- `PersistenceFoundationTests.OnlyDocsPartialHnswIndex_ExistsInDatabase` enforces that `ix_retrieval_chunks_docs_hnsw` is the sole `hnsw`/`ivfflat` index until the `code` ([M8](../milestones/M008-code-knowledge-track-b.md)) and `api_specs` ([M9](../milestones/M009-api-contracts-query-router.md)) profiles land.

---

## 5. Migration vs. EF Core Configuration Alignment Notes

Verified by comparing `0001`–`0009` against `HemouWriteDbContext.cs` and all 11 `*EntityConfiguration.cs` files (6 `Knowledge` + 2 `Conversation` + 3 `Workflow`; enforced at runtime by `PersistenceFoundationTests.EfCoreModel_AlignsWithDbUpSchemaInInformationSchema`):

1. **All 11 EF-mapped tables (6 `knowledge` + 2 `conversation` + 3 `workflow`) have 100% column-name alignment** between DbUp migrations and EF Core configurations (`StoredBlobEntityConfiguration`, `DocumentEntityConfiguration` incl. `0008` `acl_overridden*`, `IngestionJobEntityConfiguration` incl. `0007` `created_by` & `target_document_id`, `RevisionGroupEntityConfiguration`, `ExtractedFieldEntityConfiguration`, `ReviewItemEntityConfiguration`, `ConversationEntityConfiguration`, `MessageEntityConfiguration`, `WorkflowRunEntityConfiguration`, `WorkflowStepEntityConfiguration`, `ApprovalRequestEntityConfiguration` incl. `ActionDiff` `ComplexProperty` and `dispatch_attempted_at`).
2. **Intentional EF Core FK omissions (ADR-0003 — DbUp owns DDL):**
   - `DocumentEntityConfiguration` does not declare `.HasOne<StoredBlob>()` for `blob_hash` → `knowledge.blobs(hash)` (enforced in SQL by `0001`).
   - `RevisionGroupEntityConfiguration` does not declare `.HasOne<Document>()` for `current_document_id` → `knowledge.documents(id)` (enforced in SQL by `0003` as `DEFERRABLE INITIALLY DEFERRED`; omitting it in EF Core avoids circular save-ordering graphs).
   - `IngestionJobEntityConfiguration` maps `target_document_id` without a FK (matching SQL `0007`, which intentionally omits a FK so historical `SingleDocument` job records survive document deletion).
   - `ApprovalRequestEntityConfiguration` maps `workflow_run_id` without `.HasOne<WorkflowRun>()` (enforced in SQL by `0009` with `ON DELETE CASCADE`; `WorkflowRun` and `ApprovalRequest` are separate aggregate roots).
   - Unique constraints, `CHECK` constraints, `EXCLUDE` constraints, default SQL expressions, and indexes are owned exclusively by DbUp SQL scripts, not EF Core fluent API.
3. **Intentional EF Core non-mapping of `retrieval.*` and `conversation.message_citations`:**
   - `retrieval.chunks` and `retrieval.document_metadata` are excluded from `HemouWriteDbContext` by design (Decision X1 / ADR-0003) and accessed via `PostgresRetrievalProjectionWriter` and the retrieval read stores.
   - `conversation.message_citations` is intentionally unmapped in EF Core (`MessageEntityConfiguration` calls `builder.Ignore(x => x.Citations)`); `EfConversationRepository` persists citations via `SaveCitationsAsync` (`NpgsqlCommand` on `IDbSession`) and hydrates them in `GetAsync`.
4. **Idempotent `IF NOT EXISTS` column clauses in `0003` & one-time backfill in `0006`:**
   - `0003_document_intelligence_schema.sql` repeats `ADD COLUMN IF NOT EXISTS` for four M2-seam columns already introduced in `0001` (`knowledge.documents.extractor_version`, `knowledge.documents.is_outdated`, `retrieval.chunks.document_type`, `retrieval.chunks.is_current_revision`); these are harmless no-ops on databases bootstrapped from `0001`.
   - `0006_hybrid_retrieval_and_conversations.sql` runs an idempotent backfill (`INSERT INTO retrieval.document_metadata ... SELECT ... FROM knowledge.documents WHERE status <> 'Deleted' AND cardinality(allowed_principals) > 0 ON CONFLICT (document_id) DO NOTHING`) to seed M1–M2 documents into the new metadata projection.
5. **Nullable geometry columns with retained `CHECK (... > 0)` (`0005`):** Migration `0005` dropped `NOT NULL` on `knowledge.extracted_fields.page_width_pdf_units`, `page_height_pdf_units`, and `bbox` (supporting fields without PDF bounding boxes, e.g., header/text-only or human-added fields). The `0003` `CHECK (page_width_pdf_units > 0)` and `CHECK (page_height_pdf_units > 0)` constraints remain active and allow `NULL` under PostgreSQL three-valued logic.
6. **Value comparers & column-type nuances:**
   - `ExtractedFieldEntityConfiguration` configures JSONB serialization on `Bbox` without an explicit `ValueComparer<BoundingBox>` (`BoundingBox` is an immutable value record; worth keeping in mind if mutable properties are ever added).
   - `WorkflowRunEntityConfiguration` and `ApprovalRequestEntityConfiguration` map backing field `_involvedDocumentIds` (`List<Guid>`) to `uuid[]` without explicit `ValueComparer<List<Guid>>` (benign because involved document IDs are set at creation and not mutated in place).
   - `ApprovalRequestEntityConfiguration` maps `PayloadHash` without `.HasColumnType("char(64)")` while SQL `0009` declares `char(64) NOT NULL` (benign because SHA-256 hex strings are fixed 64 characters).
7. **Domain-enforced vs. SQL-enforced value constraints & naming:**
   - `knowledge.blobs.hash` enforces `CHECK (hash ~ '^[0-9a-f]{64}$')` in SQL (`0001`), whereas `knowledge.documents.content_hash` (`char(64)`) and `workflow.approval_requests.payload_hash` (`char(64)`) rely on domain/application hashing rather than SQL regex `CHECK`s.
   - `conversation.messages.role` is `text NOT NULL` with no SQL `CHECK` constraint (`user`/`assistant` values are enforced in the `Message` domain entity).
   - `workflow.workflow_runs` and `workflow.approval_requests` name their optimistic concurrency column `row_version` (`integer`), whereas `knowledge.*` and `conversation.conversations` use `version` (`int`).
   - `ConversationEntityConfiguration`, `WorkflowRunEntityConfiguration`, and `ApprovalRequestEntityConfiguration` rely on EF Core convention to ignore `AggregateRoot.DomainEvents` (`IReadOnlyCollection<IDomainEvent>`), whereas the `Knowledge` configurations call `builder.Ignore(x => x.DomainEvents)` explicitly (no schema impact).

---

## 6. Milestone Schema Evolution Log

Cross-links follow Directive A-15 3-digit naming (`docs/milestones/M001-*.md`..`M011-*.md`, `docs/plans/m002-prep-digest.md`..`m011-prep-digest.md`).

### Completed Milestones

| Milestone | Spec / Plan | Migrations | Schema Changes Summary |
| :--- | :--- | :--- | :--- |
| **M1 — Ingestion Core & Open File Model** | [M001 Spec](../milestones/M001-ingestion-core-open-file-model.md) | `0001_initial_schema.sql`<br>`0002_job_lease_token.sql` | Enabled `vector` extension; created `knowledge`, `retrieval`, and `hemou_meta` (DbUp) schemas; added `knowledge.blobs`, `knowledge.documents`, `knowledge.ingestion_jobs`, and `retrieval.chunks` (unfixed `vector`, stored generated `tsv`, GIN indexes on `metadata`, `tsv`, `allowed_principals`, partial unique active-source job index, M2 seam columns); added `knowledge.ingestion_jobs.lease_token` fencing column (`0002`). |
| **M2 — Document Intelligence** | [M002 Spec](../milestones/M002-document-intelligence.md) · [M002 Prep Digest](../plans/m002-prep-digest.md) | `0003_document_intelligence_schema.sql`<br>`0004_revision_and_review_unique_indexes.sql`<br>`0005_deferrable_current_revision_constraint.sql` | Added `knowledge.revision_groups`, `knowledge.extracted_fields`, and `knowledge.review_items`; extended `knowledge.documents` with classification & revision columns (`classification_confidence`, `classification_method`, `classifier_version`, `revision_group_id`, `revision_label`, `is_current_revision`) and btree indexes on `documents` & `retrieval.chunks` (`0003`); added partial unique pending review dedup index (`ux_knowledge_review_items_pending_dedup`) and temporary current-revision unique index (`0004`); enabled `btree_gist`, replaced non-deferrable current-revision unique index with deferrable GiST exclusion constraint `ex_documents_single_current`, and dropped `NOT NULL` on `extracted_fields` geometry columns (`0005`). |
| **M3 — Hybrid Search & Cited Answers** | [M003 Spec](../milestones/M003-hybrid-search-cited-answers.md) · [M003 Prep Digest](../plans/m003-prep-digest.md) | `0006_hybrid_retrieval_and_conversations.sql` | Added partial expression HNSW index `ix_retrieval_chunks_docs_hnsw` on `retrieval.chunks` (`docs` profile `vector(1024)` cosine ops); added `retrieval.document_metadata` projection table (4 indexes: 2 GIN on `metadata` & `allowed_principals`, 2 btree on `(document_type, is_current_revision)` & `source`) with idempotent backfill from `knowledge.documents`; created `conversation` schema with `conversations`, `messages` (FK CASCADE), and `message_citations` (FK CASCADE, logical refs to `chunk_id`/`document_id`) plus 3 btree indexes. |
| **M4 — Identity & Authorized Tools** | [M004 Spec](../milestones/M004-identity-authorized-tools.md) · [M004 Prep Digest](../plans/m004-prep-digest.md) | `0007_upload_jobs_and_creator.sql`<br>`0008_document_acl_overrides.sql` | Extended `knowledge.ingestion_jobs` with `created_by` and `target_document_id` (logical ref for `SingleDocument` upload/reprocess jobs) and recreated `ux_knowledge_ingestion_jobs_active_source` with `WHERE status IN ('Queued', 'Running') AND kind <> 'SingleDocument'` (`0007`); extended `knowledge.documents` with `acl_overridden`, `acl_overridden_by`, and `acl_overridden_at` to record explicit ACL overrides (`0008`). No new tables or schemas (Keycloak OIDC JWT auth and read-only user-delegated tool forwarding are stateless). |
| **M5 — Workflows & Approvals** | [M005 Spec](../milestones/M005-workflows-approvals.md) · [M005 Prep Digest](../plans/m005-prep-digest.md) | `0009_workflows_and_approvals.sql` | Created `workflow` schema with `workflow_runs` (9 cols, Agent Framework JSON checkpoint `serialized_agent_state`, `row_version`, logical refs to `conversation_id` and `involved_document_ids[]`), `workflow_steps` (7 cols, FK CASCADE to `workflow_runs`, `UNIQUE(workflow_run_id, ordinal)`), and `approval_requests` (24 cols, FK CASCADE to `workflow_runs`, `ActionDiff` columns, `idempotency_key` unique constraint `uq_approval_requests_idempotency_key`, `payload_hash`, `execution_intent_recorded_at`, `dispatch_attempted_at`, `expires_at`, `row_version`, logical `involved_document_ids[]`) plus 4 btree indexes (`ix_workflow_runs_conversation_id`, `ix_workflow_steps_workflow_run_id`, `ix_workflow_approval_requests_workflow_run_id`, `ix_workflow_approval_requests_status_expires_at`). |

### Planned Milestone Sync Tracker (M6–M11)

> This document is maintained in place after each milestone's migrations land. Entries below will be promoted to **Completed Milestones** and reflected in Sections 1–5 upon each milestone sync.

| Milestone | Spec / Plan | Migrations | Status | Expected Schema Areas |
| :--- | :--- | :--- | :---: | :--- |
| **M6 — Audit, Observability & Evaluation** | [M006 Spec](../milestones/M006-audit-observability-evaluation.md) · [M006 Prep Digest](../plans/m006-prep-digest.md) | *(pending)* | Pending | Append-only hash-chained `audit` tables (entries & redactable payloads) and evaluation run tracking. |
| **M7 — More Formats, OCR & Enterprise Hardening** | [M007 Spec](../milestones/M007-more-formats-hardening.md) · [M007 Prep Digest](../plans/m007-prep-digest.md) | *(pending)* | Pending | OCR status/reprocessing support, connector/source administration tables. |
| **M8 — Code Knowledge (Track B)** | [M008 Spec](../milestones/M008-code-knowledge-track-b.md) · [M008 Prep Digest](../plans/m008-prep-digest.md) | *(pending)* | Pending | Git/code indexing metadata & `code` index profile HNSW index. |
| **M9 — API Contracts & Query Router** | [M009 Spec](../milestones/M009-api-contracts-query-router.md) · [M009 Prep Digest](../plans/m009-prep-digest.md) | *(pending)* | Pending | OpenAPI/AsyncAPI contract indexing & `api_specs` index profile HNSW index. |
| **M10 — Service Dependency Graph & GraphRAG** | [M010 Spec](../milestones/M010-service-graph-graphrag.md) · [M010 Prep Digest](../plans/m010-prep-digest.md) | *(pending)* | Pending | Service dependency graph nodes/edges tables for blast-radius & GraphRAG traversal. |
| **M11 — Production Readiness** | [M011 Spec](../milestones/M011-production-readiness.md) · [M011 Prep Digest](../plans/m011-prep-digest.md) | *(pending)* | Pending | GDPR `DataSubjectRequest` tracking and audit payload tombstoning support. |

# Hemou Database Entity Relationship Diagram (ERD)

> **Source of Truth:** DbUp embedded SQL migrations in [`src/Hemou.Infrastructure/Persistence/Migrations/`](../../src/Hemou.Infrastructure/Persistence/Migrations/) (`0001`–`0025` complete `v1.1.2` contiguous sequence), [`DbMigrationRunner.cs`](../../src/Hemou.Infrastructure/Persistence/DbMigrationRunner.cs), and EF Core entity configurations in `HemouWriteDbContext` (`src/Hemou.Infrastructure/Knowledge/**/*EntityConfiguration.cs`, `src/Hemou.Infrastructure/Conversation/Persistence/*EntityConfiguration.cs`, `src/Hemou.Infrastructure/Workflow/Persistence/*EntityConfiguration.cs`, `src/Hemou.Infrastructure/Evaluation/*Configuration.cs`, `src/Hemou.Infrastructure/SoftwareKnowledge/Persistence/*Configuration.cs`, `src/Hemou.Infrastructure/Identity/DataSubjectRequestEntityConfiguration.cs`).
>
> **Current Sync State:** Milestones **M1–M12 + O1 A1 (`v1.1.2`)** (`0001_initial_schema.sql` through `0025_admin_document_types_legacy_validator_key.sql`) | 24 transactional scripts + 1 non-transactional concurrent-index script (`0024`)
> **Database Engine:** PostgreSQL + `pgvector` (`vector`) + `btree_gist` + `pg_trgm`
> **Architecture References:** [Domain Model](../domain-model.md) · [Architecture](../architecture.md) · [ADR-0003 (CQRS / DbUp)](../adr/0003-cqrs-efcore-write-dapper-read-dbup.md) · [ADR-0005 (SKIP LOCKED Queue)](../adr/0005-postgres-skip-locked-queue.md) · [ADR-0006 (Document Intelligence & Revision Sync)](../adr/0006-layered-document-intelligence.md) · [ADR-0007 (Hybrid Retrieval & Cited Answers)](../adr/0007-hybrid-retrieval-and-cited-answers.md) · [ADR-0008 (OIDC/PKCE, RBAC & Tool Forwarding)](../adr/0008-oidc-jwt-passthrough-and-rbac.md) · [ADR-0009 (Agent Framework Workflows & Approval Gates)](../adr/0009-agent-framework-workflows-and-approval-gates.md) · [ADR-0010 (Transactional Outbox & Hash-Chained Audit)](../adr/0010-transactional-outbox-and-hash-chained-audit.md) · [ADR-0011 (Provider Portability, Isolated Parsing & Resilience)](../adr/0011-provider-portability-and-resilience.md) · [ADR-0012 (Track B Software Knowledge & AST Indexing)](../adr/0012-track-b-software-knowledge-and-ast-indexing.md) · [ADR-0013 (API Contract Indexing & Query Routing)](../adr/0013-api-contract-indexing-and-query-routing.md) · [ADR-0014 (Postgres Service Dependency Graph & GraphRAG)](../adr/0014-postgres-service-graph-and-graphrag.md) · [ADR-0015 (Production Readiness, Observability & DSR/Audit Reconciliation)](../adr/0015-production-readiness-and-compliance.md) · [ADR-0016 (External AI Ingestion Providers, Secret Refs & Egress Policy)](../adr/0016-external-ai-ingestion-providers-and-egress-policy.md)

---

## Inventory Summary (Migrations `0001`–`0025`, `v1.1.2`)

| Category | Count | Details |
| :--- | :---: | :--- |
| **PostgreSQL Extensions** | 3 | `vector` (`0001`), `btree_gist` (`0005`), `pg_trgm` (`0014`) |
| **Schemas** | 9 | `knowledge` (6 tables), `retrieval` (4 tables), `conversation` (4 tables), `workflow` (3 tables), `audit` (2 tables), `evaluation` (2 tables), `software_knowledge` (10 tables), `identity` (1 table), `hemou_meta` (11 tables: DbUp journal + transactional outbox + 7 admin configuration tables + singleton `retrieval_cache_state`) |
| **Tables** | 43 | 32 application/domain tables + 11 infrastructure/outbox/admin/cache/journal tables in `hemou_meta` (434 total columns) |
| **Enforced SQL Foreign Keys** | 27 | 6 intra-`knowledge` (incl. self-referencing `documents.parent_document_id`, `0013`) + 3 intra-`conversation` + 2 intra-`workflow` + 1 intra-`audit` + 1 intra-`evaluation` + 11 intra-`software_knowledge` + 3 intra-`hemou_meta` (`admin_index_profiles.{embedding_provider_id, extraction_provider_id, ocr_provider_id}` → `admin_ai_providers(id)` `ON DELETE RESTRICT`, `0021`; 0 cross-schema FKs) |
| **Logical References (NO SQL FK)** | 16 | **13 Cross-Context:** 2 Decision X1 same-UoW projections (`retrieval.chunks.document_id`, `retrieval.document_metadata.document_id` → `knowledge.documents.id`), 4 Track B outbox projections (`retrieval.chunks.source_entity_id` → `software_knowledge.code_units.id` for `source_context = 'code'` & → `software_knowledge.api_contracts.id` for `source_context = 'api_contract'`; `retrieval.code_repository_acls.repository_id` → `software_knowledge.code_repositories.id`; `retrieval.api_contract_acls.api_contract_id` → `software_knowledge.api_contracts.id`), 3 citation evidence refs (`conversation.message_citations.chunk_id` → `retrieval.chunks.id` or `software_knowledge.graph_edges.id` for GraphRAG citations, `document_id` → `knowledge.documents.id`), 3 workflow refs (`workflow.workflow_runs.conversation_id` → `conversation.conversations.id`, `workflow.workflow_runs.involved_document_ids[]` & `workflow.approval_requests.involved_document_ids[]` → `knowledge.documents.id`), 1 audit provenance ref (`audit.audit_entries.source_event_id` → `hemou_meta.outbox_messages.event_id`)<br>**3 Intra-Schema:** `knowledge.ingestion_jobs.target_document_id` → `knowledge.documents.id` (`0007`), `hemou_meta.outbox_consumer_dedupe.event_id` → `hemou_meta.outbox_messages.event_id` (`0010`), `software_knowledge.graph_slices.repository_id` → `software_knowledge.code_repositories.id` (`0019`, intentionally NO FK so removal tombstone survives repository deletion) *(note: `identity.data_subject_requests` coordinates cross-context erasure via outbox events with no SQL FKs; `hemou_meta.admin_sources.index_profile` and `admin_templates.document_type` are config keys merged with `appsettings` baselines)* |
| **Primary Keys** | 43 | One per table (41 single-column incl. singletons `admin_settings.id = 1` & `retrieval_cache_state.id = 1` + 2 composite PKs: `(consumer_name, event_id)` on `hemou_meta.outbox_consumer_dedupe`, `(repository_id, commit_sha, relative_path)` on `software_knowledge.code_snapshots`) |
| **Table / Column `UNIQUE` Constraints** | 18 | `documents(source, external_id)`, `chunks(document_id, ordinal)`, `revision_groups(identity_key)`, `extracted_fields(document_id, field_name)`, `workflow_steps(workflow_run_id, ordinal)`, `uq_approval_requests_idempotency_key(idempotency_key)`, `outbox_messages(event_id)`, `audit_entries(id)`, `audit_entries(source_event_id)`, `message_feedback(message_id, user_principal)`, `eval_results(eval_run_id, question_id)`, `code_repositories(name)`, `code_units(repository_id, relative_path)`, `uq_api_contracts_repository_path UNIQUE NULLS NOT DISTINCT (repository_id, relative_path)` (`0016`), `uq_api_operations_contract_identifier(api_contract_id, identifier)` (`0016`), `uq_service_nodes_canonical_key(canonical_key)` (`0018`), `uq_node_assertions_node_repository(node_id, repository_id)` (`0018`), `uq_graph_edges_identity(from_node_id, to_node_id, edge_kind, protocol, repository_id)` (`0018`) |
| **Exclusion (`EXCLUDE`) Constraints** | 1 | `ex_documents_single_current` (`GiST`, `DEFERRABLE INITIALLY DEFERRED`, `0005`) |
| **Column / Table `CHECK` Constraints** | 106 | Across `blobs` (3), `documents` (3), `chunks` (3 incl. `chk_retrieval_chunks_knowledge_document_id`), `document_metadata` (1), `code_repository_acls` (1), `api_contract_acls` (1), `ingestion_jobs` (8 incl. `retry_count >= 0` & `ck_knowledge_ingestion_jobs_status`, `0013`), `extracted_fields` (4), `review_items` (2), `workflow_runs` (1), `workflow_steps` (2), `approval_requests` (1), `message_feedback` (1), `eval_runs` (2), `code_repositories` (4), `code_snapshots` (3), `code_units` (4), `code_symbols` (3), `api_contracts` (8), `api_operations` (3), `service_nodes` (2), `node_assertions` (9 incl. `ck_node_assertions_line_range`), `graph_edges` (11 incl. `ck_graph_edges_no_self_loop` & `ck_graph_edges_line_range`), `graph_slices` (4), `data_subject_requests` (2, `0020`), `admin_sources` (2 incl. `ck_admin_sources_data_classification`, `0021`), `admin_formats` (3), `admin_index_profiles` (4), `admin_ai_providers` (5 named `CHECK`s in `0021`), `admin_settings` (5), `retrieval_cache_state` (1, `0022`) |
| **Triggers & Trigger Functions** | 2 / 1 | `audit.prevent_audit_entry_mutation()` + `trg_audit_entries_no_update_delete` (`BEFORE UPDATE OR DELETE`, row) & `trg_audit_entries_no_truncate` (`BEFORE TRUNCATE`, statement) enforcing append-only `audit.audit_entries` (`0010`) |
| **Stored Generated Columns** | 1 | `retrieval.chunks.tsv` (`tsvector GENERATED ALWAYS AS (to_tsvector(fts_config, content)) STORED`) |
| **Active Explicit Indexes (`CREATE [UNIQUE] INDEX`)** | 59 | 13 `GIN` (incl. `ix_code_symbols_fqn_trgm` `gin_trgm_ops`, `ix_node_assertions_allowed_principals_gin`, `ix_graph_edges_allowed_principals_gin`), 39 `btree` (incl. `ix_knowledge_documents_parent_document_id`, `ix_api_contracts_repository_id`, `ix_api_operations_kind`, 4 graph traversal/repo btree indexes + 2 `lower()` expression btree indexes in `0019`, `ix_identity_data_subject_requests_subject_id` in `0020`, `ix_approval_requests_status_updated_at` in `0024`), 2 partial `btree` (`ix_outbox_messages_unprocessed`, `ix_workflow_runs_active_updated_at` in `0024`), 2 partial unique `btree` (`ux_knowledge_ingestion_jobs_active_source` redefined in `0007`, `ux_knowledge_review_items_pending_dedup`), 3 partial expression `HNSW` (`ux_knowledge_documents_current_revision` from `0004` dropped in `0005`) |
| **ANN Vector Indexes (`HNSW` / `IVFFlat`)** | 3 | `ix_retrieval_chunks_docs_hnsw` (`docs` profile `vector(1024)` cast, `0006`) + `ix_retrieval_chunks_code_hnsw` (`code` profile `vector(768)` cast, `0015`) + `ix_retrieval_chunks_api_specs_hnsw` (`api_specs` profile `vector(768)` cast, `0017`); verified by `OnlyPerProfilePartialHnswIndexes_ExistInDatabase`. |

---

## 1. Cross-Schema Overview Diagram

Solid lines (`--`) denote **enforced PostgreSQL Foreign Keys** (strictly within a single bounded-context schema). Dashed lines (`..`) denote **Logical References** with **no** SQL FK — Decision X1 cross-context projections synchronized atomically inside the same `EfCoreUnitOfWork` + `IDbSession` PostgreSQL transaction (`retrieval.*` → `knowledge.documents`), Track B outbox-driven code & API contract projections (`retrieval.chunks.source_entity_id` → `software_knowledge.code_units.id` / `software_knowledge.api_contracts.id`, `retrieval.code_repository_acls.repository_id` → `software_knowledge.code_repositories.id`, and `retrieval.api_contract_acls.api_contract_id` → `software_knowledge.api_contracts.id`), citation evidence pointers re-verified against ACLs on every read (`conversation.message_citations` → `retrieval.chunks` / `software_knowledge.graph_edges` / `knowledge.documents`), workflow cross-context references (`workflow.workflow_runs.conversation_id` → `conversation.conversations.id` and `involved_document_ids[]` → `knowledge.documents.id`, ACL-checked via `IDocumentAclChecker`), transactional outbox provenance/dedupe references (`audit.audit_entries.source_event_id` and `hemou_meta.outbox_consumer_dedupe.event_id` → `hemou_meta.outbox_messages.event_id`), the tombstone-preserving `software_knowledge.graph_slices.repository_id` pointer (`0019`), and the nullable `knowledge.ingestion_jobs.target_document_id` pointer for `SingleDocument` jobs (`0007`).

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
        uuid parent_document_id FK "NULL, self-ref -> knowledge.documents.id (SET NULL, 0013)"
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
        text status "Queued|Running|Completed|Failed|DeadLettered (0013)"
        int retry_count "DEFAULT 0, CHECK >= 0 (0013)"
        uuid lease_token "NULL, fencing token (0002)"
        text created_by "NULL, uploader/requester subject (0007)"
        uuid target_document_id "NULL, logical ref -> knowledge.documents.id (NO SQL FK, 0007)"
        int version "concurrency token"
    }

    retrieval_chunks {
        uuid id PK
        uuid document_id UK "NULL for code/api_contract (0015), Decision X1 logical ref -> knowledge.documents.id (NO SQL FK)"
        text source_context "DEFAULT 'knowledge' (knowledge|code|api_contract, 0015)"
        uuid source_entity_id "NULL, logical ref -> documents.id, code_units.id, or api_contracts.id (NO SQL FK, 0015)"
        jsonb api_locator "NULL (StoredApiLocator for api_specs, 0017)"
        int ordinal UK "UNIQUE(document_id, ordinal)"
        vector embedding "unfixed dims (atttypmod=-1), partial HNSW docs(1024) + code(768) + api_specs(768)"
        tsvector tsv "GENERATED STORED, GIN"
        text_array allowed_principals "text[], non-empty, GIN"
        text document_type "DEFAULT 'Generic'"
        bool is_current_revision "DEFAULT true"
        text index_profile "NOT NULL (docs|code|api_specs)"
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

    retrieval_code_repository_acls {
        uuid repository_id PK "Logical ref -> software_knowledge.code_repositories.id (NO SQL FK, 0015)"
        bigint acl_version "CHECK >= 1, monotonic out-of-order guard"
        text_array allowed_principals "text[] NOT NULL"
        timestamptz updated_at "DEFAULT now()"
    }

    retrieval_api_contract_acls {
        uuid api_contract_id PK "Logical ref -> software_knowledge.api_contracts.id (NO SQL FK, 0017)"
        bigint acl_version "CHECK >= 1, monotonic out-of-order guard"
        text_array allowed_principals "text[] NOT NULL ('{}' on tombstone)"
        boolean is_deleted "DEFAULT false, durable removal tombstone"
        timestamptz updated_at "DEFAULT now()"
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

    conversation_message_feedback {
        uuid id PK
        uuid message_id FK, UK "-> conversation.messages.id (CASCADE, 0011), UNIQUE(message_id, user_principal)"
        text user_principal UK "NOT NULL"
        text rating "ThumbsUp|ThumbsDown"
        text reason_tag "NULL"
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
        timestamptz status_updated_at "NOT NULL, DEFAULT now() (0022/0023)"
        int row_version "concurrency token"
    }

    audit_audit_entries {
        bigint sequence_number PK "Contiguous 0..N (genesis row = 0, append-only triggers, 0010)"
        uuid id UK "UNIQUE"
        timestamptz occurred_at "NOT NULL"
        text actor_principal "NOT NULL"
        text action_type "NOT NULL"
        uuid source_event_id UK "NULL, UNIQUE, logical ref -> hemou_meta.outbox_messages.event_id"
        char_64 payload_digest "char(64) SHA-256"
        char_64 prev_hash "char(64) SHA-256"
        char_64 entry_hash "char(64) SHA-256"
    }

    audit_audit_payloads {
        uuid audit_entry_id PK, FK "-> audit.audit_entries.id (NO ACTION, 0010)"
        jsonb redacted_payload_json "NOT NULL (PII-redacted)"
        timestamptz expires_at "NOT NULL (retention purge cutoff)"
    }

    evaluation_eval_runs {
        uuid id PK "NOT NULL (0011)"
        timestamptz run_at "NOT NULL"
        text mode "Smoke|Full"
        text dataset_version "NOT NULL"
        text status "Running|Completed|Failed"
        boolean regression_detected "DEFAULT false"
    }

    evaluation_eval_results {
        uuid id PK "NOT NULL (0011)"
        uuid eval_run_id FK, UK "-> evaluation.eval_runs.id (CASCADE), UNIQUE(eval_run_id, question_id)"
        text question_id UK "NOT NULL"
        boolean passed "NOT NULL"
    }

    software_knowledge_code_repositories {
        uuid id PK "NOT NULL (0014)"
        text name UK "UNIQUE"
        text branch "NOT NULL"
        text last_synced_commit_sha "NULL, SHA-1/SHA-256 hex"
        char_64 acl_hash "char(64) SHA-256 hex"
        text_array allowed_principals "text[], non-empty, GIN"
        bigint acl_version "CHECK >= 1, concurrency token"
    }

    software_knowledge_code_snapshots {
        uuid repository_id PK, FK "-> software_knowledge.code_repositories.id (NO ACTION, 0014)"
        text commit_sha PK "Composite PK(repository_id, commit_sha, relative_path)"
        text relative_path PK "NOT NULL"
        char_64 blob_hash "char(64) SHA-256 hex"
        text blob_storage_key "NOT NULL"
    }

    software_knowledge_code_units {
        uuid id PK "NOT NULL (0014)"
        uuid repository_id FK, UK "-> software_knowledge.code_repositories.id (CASCADE), UNIQUE(repository_id, relative_path)"
        text relative_path UK "NOT NULL"
        text language "NOT NULL"
        text commit_sha "SHA-1/SHA-256 hex"
        text_array allowed_principals "text[], non-empty, GIN"
    }

    software_knowledge_code_symbols {
        uuid id PK "NOT NULL (0014)"
        uuid code_unit_id FK "-> software_knowledge.code_units.id (CASCADE)"
        uuid repository_id FK "-> software_knowledge.code_repositories.id (CASCADE)"
        text kind "NOT NULL"
        text fully_qualified_name "GIN pg_trgm (gin_trgm_ops)"
        text_array allowed_principals "text[], non-empty, GIN"
    }

    software_knowledge_api_contracts {
        uuid id PK "NOT NULL (0016)"
        uuid repository_id FK, UK "NULL, -> software_knowledge.code_repositories.id (CASCADE), UNIQUE NULLS NOT DISTINCT(repository_id, relative_path)"
        text relative_path UK "NOT NULL"
        text contract_kind "OpenApi|AsyncApi|Protobuf"
        text_array allowed_principals "text[], non-empty, GIN"
        bigint acl_version "CHECK >= 1, concurrency token"
    }

    software_knowledge_api_operations {
        uuid id PK "NOT NULL (0016)"
        uuid api_contract_id FK, UK "-> software_knowledge.api_contracts.id (CASCADE), UNIQUE(api_contract_id, identifier)"
        text operation_kind "HttpEndpoint|AsyncChannel|RpcMethod|MessageSchema"
        text identifier UK "NOT NULL"
        text_array allowed_principals "text[], non-empty, GIN"
    }

    software_knowledge_service_nodes {
        uuid id PK "NOT NULL (0018)"
        text canonical_key UK "UNIQUE uq_service_nodes_canonical_key, btree(lower)"
        text node_kind "Service|Endpoint|Channel|EventMessage|Schema|DataStore"
        timestamptz created_at "DEFAULT now()"
    }

    software_knowledge_node_assertions {
        uuid id PK "NOT NULL (0018)"
        uuid node_id FK, UK "-> software_knowledge.service_nodes.id (CASCADE), UNIQUE(node_id, repository_id)"
        uuid repository_id FK, UK "-> software_knowledge.code_repositories.id (CASCADE)"
        text display_name "NOT NULL, btree(lower)"
        text provenance "declared|inferred|unresolved"
        text_array allowed_principals "text[], non-empty, GIN"
        bigint acl_version "CHECK >= 1"
    }

    software_knowledge_graph_edges {
        uuid id PK "NOT NULL (0018)"
        uuid from_node_id FK, UK "-> software_knowledge.service_nodes.id (CASCADE), no self-loop"
        uuid to_node_id FK, UK "-> software_knowledge.service_nodes.id (CASCADE)"
        uuid repository_id FK, UK "-> software_knowledge.code_repositories.id (CASCADE)"
        text edge_kind UK "Calls|Publishes|Consumes|OwnsEndpoint|OwnsSchema|UsesPayloadSchema|ReadsWrites"
        text protocol UK "http|grpc|amqp|kafka|sql|other"
        text provenance "declared|inferred|unresolved"
        text_array allowed_principals "text[], non-empty, GIN"
    }

    software_knowledge_graph_slices {
        uuid repository_id PK "Logical ref -> software_knowledge.code_repositories.id (NO SQL FK, tombstone survives delete, 0019)"
        text commit_sha "NULL, SHA-1/SHA-256 hex"
        bigint acl_version "CHECK >= 1, monotonic guard"
        boolean is_deleted "DEFAULT false, removal tombstone"
    }

    identity_data_subject_requests {
        uuid id PK "NOT NULL (0020)"
        text subject_id "NOT NULL, btree(subject_id, requested_at_utc DESC)"
        text request_type "Export|Delete"
        text status "Pending|InProgress|Completed|Failed"
        text requested_by "NOT NULL"
        text_array completed_steps "text[], outbox saga steps (conversation|workflow|knowledge_retrieval|audit)"
    }

    hemou_meta_schemaversions {
        serial schemaversionsid PK
        varchar_255 scriptname "NOT NULL"
        timestamp applied "NOT NULL"
    }

    hemou_meta_outbox_messages {
        bigserial id PK "NOT NULL (0010)"
        uuid event_id UK "UNIQUE"
        timestamptz occurred_at "NOT NULL"
        text event_type "NOT NULL"
        uuid claim_token "NULL (SKIP LOCKED lease)"
        timestamptz processed_at "NULL (partial index when NULL)"
    }

    hemou_meta_outbox_consumer_dedupe {
        text consumer_name PK "Composite PK(consumer_name, event_id) (0010)"
        uuid event_id PK "Logical ref -> hemou_meta.outbox_messages.event_id (NO FK)"
        timestamptz processed_at "DEFAULT now()"
    }

    hemou_meta_admin_sources {
        text name PK "NOT NULL (0012)"
        text kind "NOT NULL"
        text index_profile "NOT NULL"
        text_array allowed_principals "text[], non-empty"
        bool enabled "DEFAULT true"
        bool allow_external_ai_egress "DEFAULT false (0021)"
        text data_classification "Public|Internal|Confidential|Restricted (0021)"
        bool pii_redaction_before_external "DEFAULT true (0021)"
    }

    hemou_meta_admin_formats {
        text name PK "NOT NULL (0012)"
        text_array extensions "text[], non-empty"
        text_array mime_types "text[], non-empty"
        bool enabled "DEFAULT true"
    }

    hemou_meta_admin_document_types {
        text name PK "NOT NULL (0012)"
        jsonb classifier_rules "DEFAULT '[]'"
        jsonb fields "DEFAULT '[]'"
    }

    hemou_meta_admin_templates {
        text id PK "NOT NULL (0012)"
        text document_type "NOT NULL"
        jsonb zones "DEFAULT '[]'"
    }

    hemou_meta_admin_index_profiles {
        text name PK "NOT NULL (0012)"
        text embedding_model "NOT NULL"
        int embedding_dimensions "CHECK 64..4096"
        text embedding_provider_id FK "NULL -> hemou_meta.admin_ai_providers.id (RESTRICT, 0021)"
        text extraction_provider_id FK "NULL -> hemou_meta.admin_ai_providers.id (RESTRICT, 0021)"
        text ocr_provider_id FK "NULL -> hemou_meta.admin_ai_providers.id (RESTRICT, 0021)"
    }

    hemou_meta_admin_ai_providers {
        text id PK "NOT NULL (0012)"
        text role "NOT NULL"
        text provider "NOT NULL"
        text model "NOT NULL"
        text secret_ref "NULL, env:/file: only (0021)"
        bool is_external "DEFAULT false (0021)"
        bool is_active "DEFAULT true"
    }

    hemou_meta_admin_settings {
        int id PK "CHECK (id = 1) singleton (0012)"
        bool ocr_enabled "DEFAULT false"
        bool retrieval_cache_enabled "DEFAULT true"
    }

    hemou_meta_retrieval_cache_state {
        int id PK "CHECK (id = 1) singleton (0022)"
        bigint epoch "NOT NULL, DEFAULT 1"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    %% Enforced SQL Foreign Keys (intra-knowledge schema)
    knowledge_blobs ||--o{ knowledge_documents : "SQL FK: blob_hash (NO ACTION)"
    knowledge_revision_groups |o--o{ knowledge_documents : "SQL FK: revision_group_id (SET NULL)"
    knowledge_documents |o--o| knowledge_revision_groups : "SQL FK: current_document_id (SET NULL, DEFERRABLE)"
    knowledge_documents |o--o{ knowledge_documents : "SQL FK: parent_document_id (SET NULL, archive/email lineage)"
    knowledge_documents ||--o{ knowledge_extracted_fields : "SQL FK: document_id (CASCADE)"
    knowledge_documents ||--o{ knowledge_review_items : "SQL FK: document_id (CASCADE)"

    %% Enforced SQL Foreign Keys (intra-conversation schema)
    conversation_conversations ||--o{ conversation_messages : "SQL FK: conversation_id (CASCADE)"
    conversation_messages ||--o{ conversation_message_citations : "SQL FK: message_id (CASCADE)"
    conversation_messages ||--o{ conversation_message_feedback : "SQL FK: message_id (CASCADE)"

    %% Enforced SQL Foreign Keys (intra-workflow schema)
    workflow_workflow_runs ||--o{ workflow_workflow_steps : "SQL FK: workflow_run_id (CASCADE)"
    workflow_workflow_runs ||--o{ workflow_approval_requests : "SQL FK: workflow_run_id (CASCADE)"

    %% Enforced SQL Foreign Keys (intra-audit, intra-evaluation & intra-software_knowledge schemas)
    audit_audit_entries ||--o| audit_audit_payloads : "SQL FK: audit_entry_id -> id (NO ACTION)"
    evaluation_eval_runs ||--o{ evaluation_eval_results : "SQL FK: eval_run_id (CASCADE)"
    software_knowledge_code_repositories ||--o{ software_knowledge_code_snapshots : "SQL FK: repository_id (NO ACTION)"
    software_knowledge_code_repositories ||--o{ software_knowledge_code_units : "SQL FK: repository_id (CASCADE)"
    software_knowledge_code_units ||--o{ software_knowledge_code_symbols : "SQL FK: code_unit_id (CASCADE)"
    software_knowledge_code_repositories ||--o{ software_knowledge_code_symbols : "SQL FK: repository_id (CASCADE)"
    software_knowledge_code_repositories |o--o{ software_knowledge_api_contracts : "SQL FK: repository_id (CASCADE)"
    software_knowledge_api_contracts ||--o{ software_knowledge_api_operations : "SQL FK: api_contract_id (CASCADE)"
    software_knowledge_service_nodes ||--o{ software_knowledge_node_assertions : "SQL FK: node_id (CASCADE)"
    software_knowledge_code_repositories ||--o{ software_knowledge_node_assertions : "SQL FK: repository_id (CASCADE)"
    software_knowledge_service_nodes ||--o{ software_knowledge_graph_edges : "SQL FK: from_node_id & to_node_id (CASCADE)"
    software_knowledge_code_repositories ||--o{ software_knowledge_graph_edges : "SQL FK: repository_id (CASCADE)"

    %% Enforced SQL Foreign Keys (intra-hemou_meta schema)
    hemou_meta_admin_ai_providers |o--o{ hemou_meta_admin_index_profiles : "SQL FKs: embedding/extraction/ocr_provider_id (RESTRICT)"

    %% Logical References (NO SQL FK)
    knowledge_documents |o..o{ knowledge_ingestion_jobs : "Logical Target Ref: target_document_id (SingleDocument, NO FK)"
    knowledge_documents ||..o{ retrieval_chunks : "Decision X1 Logical Ref: document_id (same UoW, NO FK)"
    knowledge_documents ||..o| retrieval_document_metadata : "Decision X1 Logical Ref: document_id (same UoW, NO FK)"
    software_knowledge_code_units |o..o{ retrieval_chunks : "Outbox Logical Ref: source_entity_id (source_context=code, NO FK)"
    software_knowledge_code_repositories ||..o| retrieval_code_repository_acls : "Outbox Logical Ref: repository_id (acl_version guard, NO FK)"
    software_knowledge_api_contracts |o..o{ retrieval_chunks : "Outbox Logical Ref: source_entity_id (source_context=api_contract, NO FK)"
    software_knowledge_api_contracts ||..o| retrieval_api_contract_acls : "Outbox Logical Ref: api_contract_id (acl_version + is_deleted tombstone, NO FK)"
    software_knowledge_code_repositories |o..o| software_knowledge_graph_slices : "Logical Slice Ref: repository_id (acl_version + is_deleted tombstone, NO FK)"
    retrieval_chunks |o..o{ conversation_message_citations : "Logical Citation Ref: chunk_id (ACL-verified, NO FK)"
    software_knowledge_graph_edges |o..o{ conversation_message_citations : "Logical GraphRAG Citation Ref: chunk_id = edge.id (ACL-verified, NO FK)"
    knowledge_documents |o..o{ conversation_message_citations : "Logical Citation Ref: document_id (NO FK)"
    conversation_conversations |o..o{ workflow_workflow_runs : "Logical Conversation Ref: conversation_id (NO FK)"
    knowledge_documents }o..o{ workflow_workflow_runs : "Logical Array Ref: involved_document_ids[] (ACL-checked, NO FK)"
    knowledge_documents }o..o{ workflow_approval_requests : "Logical Array Ref: involved_document_ids[] (ACL-checked, NO FK)"
    hemou_meta_outbox_messages |o..o{ hemou_meta_outbox_consumer_dedupe : "Logical Dedupe Ref: event_id (NO FK)"
    hemou_meta_outbox_messages |o..o| audit_audit_entries : "Logical Outbox Ref: source_event_id -> event_id (NO FK)"
```

> **Note:** `identity.data_subject_requests` (`0020`), `hemou_meta.schemaversions`, and 5 of the 7 `hemou_meta.admin_*` tables have no SQL foreign keys (`hemou_meta.admin_index_profiles` carries 3 intra-`hemou_meta` `ON DELETE RESTRICT` FKs to `hemou_meta.admin_ai_providers` since `0021`; `DataSubjectRequest` orchestrates cross-context GDPR erasure via `hemou_meta.outbox_messages`); `knowledge.ingestion_jobs` has no SQL foreign keys and holds only an optional logical `target_document_id` pointer (`0007`) for `SingleDocument` upload/reprocess jobs.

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
        uuid parent_document_id FK "NULL -> documents(id) SET NULL, btree (0013 archive/email lineage)"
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
        text status "NOT NULL, CHECK Queued|Running|Completed|Failed|DeadLettered (ck_knowledge_ingestion_jobs_status, 0013)"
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
        int retry_count "NOT NULL, DEFAULT 0, CHECK >= 0 (0013 dead-letter threshold)"
        int version "NOT NULL, DEFAULT 1 (concurrency token)"
    }

    blobs ||--o{ documents : "blob_hash -> hash (ON DELETE NO ACTION)"
    revision_groups |o--o{ documents : "revision_group_id -> id (ON DELETE SET NULL)"
    documents |o--o| revision_groups : "current_document_id -> id (ON DELETE SET NULL, DEFERRABLE)"
    documents |o--o{ documents : "parent_document_id -> id (ON DELETE SET NULL, archive/email lineage)"
    documents ||--o{ extracted_fields : "document_id -> id (ON DELETE CASCADE)"
    documents ||--o{ review_items : "document_id -> id (ON DELETE CASCADE)"
    documents |o..o{ ingestion_jobs : "target_document_id -> id (SingleDocument logical ref, NO FK)"
```

### 2.2 `retrieval` Schema (`Retrieval` Bounded Context)

Owns denormalized search/retrieval projections (`chunks`, `document_metadata`, `code_repository_acls`, and `api_contract_acls`). Intentionally **unmapped** in `HemouWriteDbContext`; written inside the caller's UoW transaction via `PostgresRetrievalProjectionWriter` (`docs` / `knowledge`) or asynchronously via `CodeKnowledgeOutboxConsumer` / `PostgresCodeProjectionWriter` (`code`) and `ApiContractsOutboxConsumer` (`api_specs`) and read via `PostgresRetrievalChunkReader`, `PostgresHybridSearchReadStore`, `PostgresMetadataQueryReadStore`, and `PostgresChunkAclVerifier` with zero joins into `knowledge.*` or `software_knowledge.*`.

```mermaid
erDiagram
    chunks {
        uuid id PK "NOT NULL"
        uuid document_id UK "NULL for code/api_contract (0015), CHECK(source_context <> 'knowledge' OR document_id IS NOT NULL), UNIQUE(document_id, ordinal)"
        text source_context "NOT NULL, DEFAULT 'knowledge' (knowledge|code|api_contract, 0015), btree(source_context, source_entity_id)"
        uuid source_entity_id "NULL (0015), backfilled from document_id; holds code_unit_id (code) or api_contract_id (api_contract), btree"
        jsonb code_locator "NULL (0015) (StoredCodeLocator: repo/path/commit_sha/start_line/end_line/symbol_name)"
        jsonb api_locator "NULL (0017) (StoredApiLocator: contractId/relativePath/commitSha/operationIdentifier/kind/method/pathOrTopic)"
        int ordinal UK "NOT NULL, UNIQUE(document_id, ordinal)"
        text content "NOT NULL"
        jsonb locator "NOT NULL (page/line/section/char/bbox)"
        vector embedding "NULL, unfixed pgvector (atttypmod=-1), partial HNSW docs(1024) (0006) + code(768) (0015) + api_specs(768) (0017)"
        text embedding_model "NOT NULL"
        regconfig fts_config "NOT NULL, DEFAULT 'english' ('simple' for code & api_specs)"
        tsvector tsv "GENERATED ALWAYS AS (to_tsvector(fts_config, content)) STORED, GIN"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0, GIN"
        text document_type "NOT NULL, DEFAULT 'Generic' (0001/0003; language for code; contract_kind for api_specs)"
        bool is_current_revision "NOT NULL, DEFAULT true (0001/0003)"
        text index_profile "NOT NULL (docs|code|api_specs)"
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

    code_repository_acls {
        uuid repository_id PK "NOT NULL, logical ref -> software_knowledge.code_repositories.id (NO FK, 0015)"
        bigint acl_version "NOT NULL, CHECK >= 1 (monotonic out-of-order outbox ACL guard)"
        text_array allowed_principals "text[] NOT NULL"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    api_contract_acls {
        uuid api_contract_id PK "NOT NULL, logical ref -> software_knowledge.api_contracts.id (NO FK, 0017)"
        bigint acl_version "NOT NULL, CHECK >= 1 (monotonic out-of-order outbox ACL guard)"
        text_array allowed_principals "text[] NOT NULL ('{}' on removal tombstone)"
        boolean is_deleted "NOT NULL, DEFAULT false (durable tombstone prevents delayed-event resurrection)"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    document_metadata |o..o{ chunks : "Logical join on document_id (same UoW, NO SQL FK)"
```

### 2.3 `conversation` Schema (`Conversation` Bounded Context)

Owns multi-turn chat conversations, ordered messages, persisted inline citation snapshots (`0006`), and per-message user feedback (`0011`). `conversations` and `messages` are mapped in `HemouWriteDbContext` (`ConversationEntityConfiguration`, `MessageEntityConfiguration`); `message_citations` and `message_feedback` are written/hydrated via `EfConversationRepository` (`NpgsqlCommand` on shared `IDbSession`) and citations are read via `DapperConversationReadStore` with live ACL re-verification through `IChunkAclVerifier`.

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
        uuid chunk_id "NOT NULL, logical ref -> retrieval.chunks.id or software_knowledge.graph_edges.id (ACL-verified, NO FK)"
        uuid document_id "NOT NULL, logical ref -> knowledge.documents.id (NO FK)"
        jsonb locator "NOT NULL (StoredCitationLocator: title/docNumber/revision/clause/page/bbox/code/indexProfile/api/graphSeedNodeId)"
        text quote_snippet "NOT NULL"
    }

    message_feedback {
        uuid id PK "NOT NULL (0011)"
        uuid message_id FK, UK "NOT NULL -> messages(id) CASCADE, UNIQUE(message_id, user_principal), btree"
        text user_principal UK "NOT NULL, UNIQUE(message_id, user_principal)"
        text rating "NOT NULL, CHECK ThumbsUp|ThumbsDown"
        text reason_tag "NULL"
        text comment "NULL"
        timestamptz created_at "NOT NULL, DEFAULT now()"
    }

    conversations ||--o{ messages : "conversation_id -> id (ON DELETE CASCADE)"
    messages ||--o{ message_citations : "message_id -> id (ON DELETE CASCADE)"
    messages ||--o{ message_feedback : "message_id -> id (ON DELETE CASCADE)"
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
        timestamptz status_updated_at "NOT NULL, DEFAULT now(), btree(status_updated_at ASC, id ASC) (0022/0023/0024)"
        int row_version "integer NOT NULL, DEFAULT 1 (concurrency token)"
    }

    workflow_runs ||--o{ workflow_steps : "workflow_run_id -> id (ON DELETE CASCADE)"
    workflow_runs ||--o{ approval_requests : "workflow_run_id -> id (ON DELETE CASCADE)"
```

### 2.5 `audit` Schema (`Audit` Bounded Context)

Owns the tamper-evident, append-only hash-chained audit ledger (`audit_entries`, seeded with genesis row `sequence_number = 0` and protected by `UPDATE`/`DELETE`/`TRUNCATE` triggers) and separately purgeable PII-redacted payloads (`audit_payloads`) (`0010`). Intentionally **unmapped** in `HemouWriteDbContext`; written via Dapper (`AuditOutboxConsumer`, `PostgresAuditEntryRepository`, `AuditRetentionWorker`) under `pg_advisory_xact_lock(600001001)` and read via `AuditReadStore`.

```mermaid
erDiagram
    audit_entries {
        bigint sequence_number PK "NOT NULL, explicit head+1 (0..N, genesis=0), append-only triggers (0010)"
        uuid id UK "NOT NULL, UNIQUE (referenced by audit_payloads.audit_entry_id)"
        timestamptz occurred_at "NOT NULL, btree(occurred_at DESC)"
        text actor_principal "NOT NULL, btree(actor_principal)"
        text action_type "NOT NULL, btree(action_type)"
        text correlation_id "NOT NULL"
        text resource_id "NOT NULL"
        uuid source_event_id UK "NULL, UNIQUE, logical ref -> hemou_meta.outbox_messages.event_id (NO FK)"
        char_64 payload_digest "char(64) NOT NULL (canonical JSON SHA-256)"
        char_64 prev_hash "char(64) NOT NULL (previous entry_hash; 64x'0' on genesis)"
        char_64 entry_hash "char(64) NOT NULL (length-prefixed SHA-256 chain hash)"
        int chain_version "integer NOT NULL, DEFAULT 1"
    }

    audit_payloads {
        uuid audit_entry_id PK, FK "NOT NULL -> audit_entries(id) NO ACTION (0010)"
        jsonb redacted_payload_json "NOT NULL (PII-redacted JSONB)"
        timestamptz expires_at "NOT NULL, btree(expires_at) (retention purge cutoff)"
    }

    audit_entries ||--o| audit_payloads : "audit_entry_id -> id (ON DELETE NO ACTION; purged independently on expiry)"
```

### 2.6 `evaluation` Schema (`Evaluation` Bounded Context)

Owns automated RAG evaluation runs (`Smoke`/`Full`) and per-question metric outcomes (`0011`). Both tables are mapped in `HemouWriteDbContext` (`EvalRunConfiguration`, `EvalResultConfiguration`) and read via `EvalReadStore`.

```mermaid
erDiagram
    eval_runs {
        uuid id PK "NOT NULL (0011)"
        timestamptz run_at "NOT NULL, btree(run_at DESC)"
        text mode "NOT NULL, CHECK Smoke|Full"
        text dataset_version "NOT NULL"
        text model_name "NOT NULL"
        text prompt_version "NOT NULL"
        text index_version "NOT NULL"
        jsonb metrics_json "NOT NULL"
        text status "NOT NULL, CHECK Running|Completed|Failed"
        boolean regression_detected "NOT NULL, DEFAULT false"
    }

    eval_results {
        uuid id PK "NOT NULL (0011)"
        uuid eval_run_id FK, UK "NOT NULL -> eval_runs(id) CASCADE, UNIQUE(eval_run_id, question_id), btree"
        text question_id UK "NOT NULL, UNIQUE(eval_run_id, question_id)"
        jsonb metrics_json "NOT NULL"
        boolean passed "NOT NULL"
    }

    eval_runs ||--o{ eval_results : "eval_run_id -> id (ON DELETE CASCADE)"
```

### 2.7 `software_knowledge` Schema (`SoftwareKnowledge` Bounded Context — Track B)

Owns Git repository registrations, immutable commit-pinned file snapshot catalogs, AST-parsed code units, trigram-indexed code symbol catalogs (`0014`, `pg_trgm`), OpenAPI/AsyncAPI/Protobuf contract & operation catalogs (`0016`), and the PostgreSQL service dependency graph (`service_nodes`, `node_assertions`, `graph_edges`, `graph_slices`, `0018`–`0019`). `code_repositories`, `code_units`, `code_symbols`, `api_contracts`, and `api_operations` are mapped in `HemouWriteDbContext` (`CodeRepositoryConfiguration`, `CodeUnitConfiguration`, `CodeSymbolConfiguration`, `ApiContractConfiguration`, `ApiOperationConfiguration`); `code_snapshots` and all 4 service-graph tables are Dapper-managed (`DapperCodeSnapshotCatalog`, `DapperServiceGraphRepository`, `PostgresServiceGraphReadService`, `DapperGraphSourceProvider`, `DapperApiContractReadStore`). Never references `knowledge.*` or `retrieval.*` directly; communicates with `Retrieval` through transactional outbox events (`CodeUnitIndexedV1`, `CodeUnitRemovedV1`, `RepositoryAclChangedV1`, `ApiContractIndexedV1`, `ApiContractRemovedV1`, `ApiContractAclChangedV1`) and the live `IServiceGraphReadService` contract for GraphRAG.

```mermaid
erDiagram
    code_repositories {
        uuid id PK "NOT NULL (0014)"
        text name UK "NOT NULL, UNIQUE"
        text remote_url "NOT NULL (credential-free)"
        text branch "NOT NULL"
        text last_synced_commit_sha "NULL, CHECK ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'"
        char_64 acl_hash "char(64) NOT NULL, CHECK ~ '^[0-9a-f]{64}$'"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0, GIN"
        bigint acl_version "NOT NULL, DEFAULT 1, CHECK >= 1 (monotonic concurrency token)"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    code_snapshots {
        uuid repository_id PK, FK "NOT NULL -> code_repositories(id) NO ACTION, Composite PK(repository_id, commit_sha, relative_path) (0014)"
        text commit_sha PK "NOT NULL, CHECK ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'"
        text relative_path PK "NOT NULL"
        char_64 blob_hash "char(64) NOT NULL, CHECK ~ '^[0-9a-f]{64}$'"
        text blob_storage_key "NOT NULL (offline snapshot store key)"
        text language "NOT NULL, DEFAULT 'unknown'"
        int line_count "NOT NULL, DEFAULT 0, CHECK >= 0"
        timestamptz created_at "NOT NULL, DEFAULT now()"
    }

    code_units {
        uuid id PK "NOT NULL (0014)"
        uuid repository_id FK, UK "NOT NULL -> code_repositories(id) CASCADE, UNIQUE(repository_id, relative_path), btree"
        text relative_path UK "NOT NULL, UNIQUE(repository_id, relative_path)"
        text language "NOT NULL"
        char_64 file_hash "char(64) NOT NULL, CHECK ~ '^[0-9a-f]{64}$'"
        text commit_sha "NOT NULL, CHECK ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'"
        int line_count "NOT NULL, CHECK >= 0"
        boolean has_parse_errors "NOT NULL, DEFAULT false"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0, GIN"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    code_symbols {
        uuid id PK "NOT NULL (0014)"
        uuid code_unit_id FK "NOT NULL -> code_units(id) CASCADE, btree"
        uuid repository_id FK "NOT NULL -> code_repositories(id) CASCADE, btree"
        text kind "NOT NULL"
        text fully_qualified_name "NOT NULL, GIN (gin_trgm_ops)"
        text signature "NOT NULL"
        text doc_comment "NULL"
        int start_line "NOT NULL, CHECK >= 1"
        int end_line "NOT NULL, CHECK >= start_line"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0, GIN"
    }

    api_contracts {
        uuid id PK "NOT NULL (0016)"
        uuid repository_id FK, UK "NULL -> code_repositories(id) CASCADE, UNIQUE NULLS NOT DISTINCT(repository_id, relative_path), btree"
        text source_name "NOT NULL, CHECK length(btrim) > 0"
        text relative_path UK "NOT NULL, CHECK length(btrim) > 0, UNIQUE NULLS NOT DISTINCT(repository_id, relative_path)"
        text contract_kind "NOT NULL, CHECK OpenApi|AsyncApi|Protobuf"
        text spec_version "NOT NULL"
        text title "NULL"
        text version "NULL"
        text commit_sha "NULL, CHECK ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'"
        char_64 file_hash "char(64) NOT NULL, CHECK ~ '^[0-9a-f]{64}$'"
        char_64 dependency_fingerprint "char(64) NOT NULL, CHECK ~ '^[0-9a-f]{64}$'"
        jsonb security_schemes_json "NOT NULL, DEFAULT '[]'"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0, GIN"
        bigint acl_version "NOT NULL, DEFAULT 1, CHECK >= 1 (monotonic concurrency token)"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    api_operations {
        uuid id PK "NOT NULL (0016)"
        uuid api_contract_id FK, UK "NOT NULL -> api_contracts(id) CASCADE, UNIQUE(api_contract_id, identifier)"
        text operation_kind "NOT NULL, CHECK HttpEndpoint|AsyncChannel|RpcMethod|MessageSchema, btree"
        text identifier UK "NOT NULL, CHECK length(btrim) > 0, UNIQUE(api_contract_id, identifier)"
        text method_or_direction "NULL"
        text path_or_topic "NULL"
        text summary "NULL"
        jsonb request_schema_json "NULL"
        jsonb response_schema_json "NULL"
        jsonb effective_auth_requirements_json "NOT NULL, DEFAULT {kind: unknown}"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0, GIN"
    }

    service_nodes {
        uuid id PK "NOT NULL (0018)"
        text canonical_key UK "NOT NULL, CHECK length(btrim) > 0, UNIQUE uq_service_nodes_canonical_key, btree(lower)"
        text node_kind "NOT NULL, CHECK Service|Endpoint|Channel|EventMessage|Schema|DataStore"
        timestamptz created_at "NOT NULL, DEFAULT now()"
    }

    node_assertions {
        uuid id PK "NOT NULL (0018)"
        uuid node_id FK, UK "NOT NULL -> service_nodes(id) CASCADE, UNIQUE uq_node_assertions_node_repository(node_id, repository_id)"
        uuid repository_id FK, UK "NOT NULL -> code_repositories(id) CASCADE, btree(repository_id)"
        text commit_sha "NOT NULL, CHECK ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'"
        text display_name "NOT NULL, CHECK length(btrim) > 0, btree(lower)"
        text_array aliases "text[] NOT NULL, DEFAULT '{}'"
        jsonb metadata_json "NOT NULL, DEFAULT '{}'"
        text evidence_file_path "NULL, CHECK IS NULL OR length(btrim) > 0"
        int evidence_start_line "NULL, CHECK IS NULL OR >= 1"
        int evidence_end_line "NULL, CHECK ck_node_assertions_line_range"
        text provenance "NOT NULL, CHECK declared|inferred|unresolved"
        real confidence "NOT NULL, CHECK 0..1"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0, GIN"
        bigint acl_version "NOT NULL, CHECK >= 1"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    graph_edges {
        uuid id PK "NOT NULL (0018)"
        uuid from_node_id FK, UK "NOT NULL -> service_nodes(id) CASCADE, CHECK <> to_node_id, btree(from_node_id)"
        uuid to_node_id FK, UK "NOT NULL -> service_nodes(id) CASCADE, btree(to_node_id)"
        text edge_kind UK "NOT NULL, CHECK Calls|Publishes|Consumes|OwnsEndpoint|OwnsSchema|UsesPayloadSchema|ReadsWrites"
        text protocol UK "NOT NULL, CHECK http|grpc|amqp|kafka|sql|other"
        uuid repository_id FK, UK "NOT NULL -> code_repositories(id) CASCADE, UNIQUE uq_graph_edges_identity, btree(repository_id)"
        text commit_sha "NOT NULL, CHECK ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'"
        text evidence_file_path "NOT NULL, CHECK length(btrim) > 0"
        int evidence_start_line "NOT NULL, CHECK >= 1"
        int evidence_end_line "NOT NULL, CHECK >= evidence_start_line"
        text provenance "NOT NULL, CHECK declared|inferred|unresolved"
        real confidence "NOT NULL, CHECK 0..1"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0, GIN"
        bigint acl_version "NOT NULL, CHECK >= 1"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    graph_slices {
        uuid repository_id PK "NOT NULL, logical ref -> code_repositories(id) (NO SQL FK, tombstone survives delete, 0019)"
        text commit_sha "NULL, CHECK IS NULL OR ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'"
        bigint acl_version "NOT NULL, CHECK >= 1 (monotonic stale-write guard)"
        boolean is_deleted "NOT NULL, DEFAULT false (durable removal tombstone)"
        int node_count "NOT NULL, DEFAULT 0, CHECK >= 0"
        int edge_count "NOT NULL, DEFAULT 0, CHECK >= 0"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    code_repositories ||--o{ code_snapshots : "repository_id -> id (ON DELETE NO ACTION)"
    code_repositories ||--o{ code_units : "repository_id -> id (ON DELETE CASCADE)"
    code_units ||--o{ code_symbols : "code_unit_id -> id (ON DELETE CASCADE)"
    code_repositories ||--o{ code_symbols : "repository_id -> id (ON DELETE CASCADE)"
    code_repositories |o--o{ api_contracts : "repository_id -> id (ON DELETE CASCADE)"
    api_contracts ||--o{ api_operations : "api_contract_id -> id (ON DELETE CASCADE)"
    service_nodes ||--o{ node_assertions : "node_id -> id (ON DELETE CASCADE)"
    code_repositories ||--o{ node_assertions : "repository_id -> id (ON DELETE CASCADE)"
    service_nodes ||--o{ graph_edges : "from_node_id & to_node_id -> id (ON DELETE CASCADE)"
    code_repositories ||--o{ graph_edges : "repository_id -> id (ON DELETE CASCADE)"
    code_repositories |o..o| graph_slices : "repository_id -> id (Logical Slice Guard, NO FK)"
```

### 2.8 `identity` Schema (`Identity & Access` Bounded Context)

Owns GDPR-style data subject export and deletion requests (`data_subject_requests`, `0020`). Mapped in `HemouWriteDbContext` (`DataSubjectRequestEntityConfiguration`) and written via `PostgresDataSubjectRequestRepository`; step progress updates and completion emission (`DataSubjectDeletionCompletedV1`) run via Dapper (`PostgresDataSubjectDeletionStepTracker` using `SELECT ... FOR UPDATE`), read queries run via `PostgresDataSubjectRequestReadStore`, and retention cleanup runs via `DsrRetentionWorker`. Cross-context erasure coordinates through `hemou_meta.outbox_messages` (`UserDataDeletionRequestedV1`) without direct cross-schema writes or foreign keys.

```mermaid
erDiagram
    data_subject_requests {
        uuid id PK "NOT NULL (0020)"
        text subject_id "NOT NULL, btree(subject_id, requested_at_utc DESC)"
        text request_type "NOT NULL, CHECK Export|Delete"
        text status "NOT NULL, CHECK Pending|InProgress|Completed|Failed"
        text requested_by "NOT NULL"
        timestamptz requested_at_utc "NOT NULL, DEFAULT now(), btree(subject_id, requested_at_utc DESC)"
        timestamptz completed_at_utc "NULL"
        text failure_reason "NULL"
        text reason "NULL"
        text_array completed_steps "text[] NOT NULL, DEFAULT '{}' (conversation|workflow|knowledge_retrieval|audit)"
    }
```

### 2.9 `hemou_meta` Schema (Infrastructure — DbUp Journal, Transactional Outbox & Admin Configuration)

Schema created by `DbMigrationRunner.RunMigrations()` for DbUp's `schemaversions` journal (`WithTransactionPerScript()`), extended in `0010` with the transactional outbox (`outbox_messages`, flushed atomically by `OutboxUnitOfWorkDecorator` on the active `IDbSession` transaction and claimed via `FOR UPDATE SKIP LOCKED` by `OutboxDispatcherService`) and per-consumer idempotency table (`outbox_consumer_dedupe`), extended in `0012` with 7 Dapper-managed runtime admin configuration override tables (`admin_sources`, `admin_formats`, `admin_document_types`, `admin_templates`, `admin_index_profiles`, `admin_ai_providers`, and singleton `admin_settings`, merged over `appsettings` baselines by `AdminConfigurationSnapshotProvider`), and extended in `0021` with external AI ingestion provider capabilities, reference-only `secret_ref` constraints, source egress/classification policies, and per-stage provider FKs (`ON DELETE RESTRICT`) from `admin_index_profiles` to `admin_ai_providers`. All 10 tables are intentionally unmapped in `HemouWriteDbContext`.

```mermaid
erDiagram
    schemaversions {
        serial schemaversionsid PK "int4 NOT NULL, DbUp auto-increment PK"
        varchar_255 scriptname "varchar(255) NOT NULL, embedded migration resource name"
        timestamp applied "timestamp NOT NULL, execution timestamp"
    }

    outbox_messages {
        bigserial id PK "NOT NULL (0010), partial btree(occurred_at, id) WHERE processed_at IS NULL"
        uuid event_id UK "NOT NULL, UNIQUE"
        timestamptz occurred_at "NOT NULL"
        text event_type "NOT NULL"
        int schema_version "integer NOT NULL, DEFAULT 1"
        jsonb payload_json "NOT NULL"
        text correlation_id "NULL"
        uuid claim_token "NULL (SKIP LOCKED lease token)"
        timestamptz claimed_until "NULL (lease expiry)"
        int attempt_count "integer NOT NULL, DEFAULT 0"
        timestamptz processed_at "NULL"
        text error "NULL (DEAD_LETTER: prefix at max retries)"
    }

    outbox_consumer_dedupe {
        text consumer_name PK "NOT NULL, Composite PK(consumer_name, event_id) (0010)"
        uuid event_id PK "NOT NULL, Composite PK(consumer_name, event_id), logical ref -> outbox_messages(event_id) (NO FK)"
        timestamptz processed_at "NOT NULL, DEFAULT now()"
    }

    admin_sources {
        text name PK "NOT NULL (0012)"
        text kind "NOT NULL"
        text root_path "NOT NULL"
        text index_profile "NOT NULL (merged config key)"
        text_array allowed_principals "text[] NOT NULL, CHECK cardinality > 0"
        bool enabled "NOT NULL, DEFAULT true"
        bool allow_external_ai_egress "NOT NULL, DEFAULT false (0021)"
        text data_classification "NOT NULL, DEFAULT 'Internal', CHECK Public|Internal|Confidential|Restricted (0021)"
        bool pii_redaction_before_external "NOT NULL, DEFAULT true (0021)"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    admin_formats {
        text name PK "NOT NULL (0012)"
        text_array extensions "text[] NOT NULL, CHECK cardinality > 0"
        text_array mime_types "text[] NOT NULL, CHECK cardinality > 0"
        bool enabled "NOT NULL, DEFAULT true"
        bigint max_bytes "NULL, CHECK IS NULL OR > 0"
        text parser_name "NULL"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    admin_document_types {
        text name PK "NOT NULL (0012)"
        text description "NOT NULL, DEFAULT ''"
        jsonb classifier_rules "NOT NULL, DEFAULT '[]'"
        jsonb fields "NOT NULL, DEFAULT '[]'"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    admin_templates {
        text id PK "NOT NULL (0012)"
        text document_type "NOT NULL (merged config key)"
        jsonb signature_rules "NOT NULL, DEFAULT '[]'"
        jsonb zones "NOT NULL, DEFAULT '[]'"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    admin_index_profiles {
        text name PK "NOT NULL (0012)"
        text embedding_model "NOT NULL"
        int embedding_dimensions "NOT NULL, CHECK BETWEEN 64 AND 4096"
        text full_text_config "NOT NULL"
        int target_tokens "NOT NULL, CHECK > 0"
        int max_tokens "NOT NULL, CHECK >= target_tokens"
        int overlap_tokens "NOT NULL, CHECK >= 0 AND < target_tokens"
        text embedding_provider_id FK "NULL -> admin_ai_providers(id) ON DELETE RESTRICT (0021)"
        text extraction_provider_id FK "NULL -> admin_ai_providers(id) ON DELETE RESTRICT (0021)"
        text ocr_provider_id FK "NULL -> admin_ai_providers(id) ON DELETE RESTRICT (0021)"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    admin_ai_providers {
        text id PK "NOT NULL (0012)"
        text role "NOT NULL"
        text provider "NOT NULL"
        text endpoint "NOT NULL"
        text model "NOT NULL"
        text deployment_name "NULL"
        text secret_ref "NULL, CHECK env:/file: format without '..' (ck_admin_ai_providers_secret_ref_format, 0021)"
        bool is_active "NOT NULL, DEFAULT true"
        bool supports_embeddings "NOT NULL, DEFAULT false (0021)"
        bool supports_extraction "NOT NULL, DEFAULT false (0021)"
        bool supports_ocr "NOT NULL, DEFAULT false (0021)"
        text auth_scheme "NOT NULL, DEFAULT 'bearer', CHECK none|bearer|api-key|custom-header (0021)"
        text auth_header_name "NULL (0021)"
        bool is_external "NOT NULL, DEFAULT false (0021)"
        int embedding_dimensions "NULL, CHECK 64..4096 (0021)"
        int max_requests_per_minute "NULL, CHECK > 0 (0021)"
        bigint max_tokens_per_day "NULL, CHECK > 0 (0021)"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    admin_settings {
        int id PK "NOT NULL, CHECK (id = 1) singleton (0012)"
        bool ocr_enabled "NOT NULL, DEFAULT false"
        text_array ocr_languages "text[] NOT NULL, DEFAULT ARRAY['eng']"
        bigint max_upload_bytes "NOT NULL, DEFAULT 52428800, CHECK > 0"
        int worker_timeout_seconds "NOT NULL, DEFAULT 60, CHECK > 0"
        int worker_memory_mb "NOT NULL, DEFAULT 512, CHECK >= 64"
        bool retrieval_cache_enabled "NOT NULL, DEFAULT true"
        int retrieval_cache_ttl_seconds "NOT NULL, DEFAULT 60, CHECK > 0"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    retrieval_cache_state {
        int id PK "NOT NULL, CHECK (id = 1) singleton (0022)"
        bigint epoch "NOT NULL, DEFAULT 1"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    admin_ai_providers |o--o{ admin_index_profiles : "embedding_provider_id / extraction_provider_id / ocr_provider_id -> id (ON DELETE RESTRICT)"
    outbox_messages |o..o{ outbox_consumer_dedupe : "Logical Dedupe Ref: event_id -> event_id (NO SQL FK)"
```

---

## 3. Complete Schema Reference Tables

### 3.1 Table Catalog, Ownership, Constraints & Indexes

| Schema.Table | Bounded Context | Aggregate / Projection Owner | Primary Key | Foreign Keys & Logical Refs | Unique / Check / Exclusion Constraints | Active Indexes (excl. PK & `UNIQUE` backing) | Migrations |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **`knowledge.blobs`** | Knowledge | `StoredBlob` (Aggregate Root) | `hash` (`char(64)`) | *(referenced by `knowledge.documents.blob_hash`)* | `CHECK (hash ~ '^[0-9a-f]{64}$')`<br>`CHECK (size_bytes >= 0)`<br>`CHECK (reference_count >= 0)` | *(PK only)* | `0001` |
| **`knowledge.documents`** | Knowledge | `Document` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `blob_hash` → `knowledge.blobs(hash)` (`NO ACTION`)<br>**SQL FK:** `revision_group_id` → `knowledge.revision_groups(id)` (`ON DELETE SET NULL`)<br>**SQL FK:** `parent_document_id` → `knowledge.documents(id)` (`ON DELETE SET NULL`, `0013`) | `UNIQUE (source, external_id)`<br>`CHECK (size_bytes >= 0)`<br>`CHECK (cardinality(allowed_principals) > 0)`<br>`CHECK (classification_confidence IS NULL OR (classification_confidence >= 0.0 AND classification_confidence <= 1.0))`<br>**`EXCLUDE` (`0005`):** `ex_documents_single_current` `EXCLUDE USING gist (revision_group_id WITH =) WHERE (is_current_revision AND revision_group_id IS NOT NULL) DEFERRABLE INITIALLY DEFERRED` | `ix_knowledge_documents_metadata_gin` (`GIN (metadata)`, `0001`)<br>`ix_knowledge_documents_revision_group_id` (`btree (revision_group_id)`, `0003`)<br>`ix_knowledge_documents_type_current` (`btree (document_type, is_current_revision)`, `0003`)<br>`ix_knowledge_documents_parent_document_id` (`btree (parent_document_id)`, `0013`)<br>*(GiST index backs `ex_documents_single_current`; `ux_knowledge_documents_current_revision` from `0004` was dropped in `0005`)* | `0001`, `0003`, `0004`, `0005`, `0008`, `0013` |
| **`knowledge.revision_groups`** | Knowledge | `RevisionGroup` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `current_document_id` → `knowledge.documents(id)` (`ON DELETE SET NULL DEFERRABLE INITIALLY DEFERRED`) | `UNIQUE (identity_key)` | *(PK + `UNIQUE (identity_key)`)* | `0003` |
| **`knowledge.extracted_fields`** | Knowledge | `ExtractedField` (Child Entity of `Document`) | `id` (`uuid`) | **SQL FK:** `document_id` → `knowledge.documents(id)` (`ON DELETE CASCADE`) | `UNIQUE (document_id, field_name)`<br>`CHECK (confidence >= 0.0 AND confidence <= 1.0)`<br>`CHECK (page >= 1)`<br>`CHECK (page_width_pdf_units > 0)` *(nullable since `0005`)*<br>`CHECK (page_height_pdf_units > 0)` *(nullable since `0005`)* | `ix_knowledge_extracted_fields_document_id` (`btree (document_id)`, `0003`) | `0003`, `0005` |
| **`knowledge.review_items`** | Knowledge | `ReviewItem` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `document_id` → `knowledge.documents(id)` (`ON DELETE CASCADE`) | `CHECK (status IN ('Pending', 'Accepted', 'Corrected', 'Rejected'))`<br>`CHECK (decision IS NULL OR decision IN ('Accept', 'Correct', 'Reject'))` | `ix_knowledge_review_items_status_created_at` (`btree (status, created_at)`, `0003`)<br>`ix_knowledge_review_items_document_id` (`btree (document_id)`, `0003`)<br>`ux_knowledge_review_items_pending_dedup` (partial unique `btree (document_id, COALESCE(field_name, ''), reason) WHERE status = 'Pending'`, `0004`) | `0003`, `0004` |
| **`knowledge.ingestion_jobs`** | Knowledge | `IngestionJob` (Aggregate Root) | `id` (`uuid`) | **Logical Ref (NO SQL FK):** `target_document_id` → `knowledge.documents(id)` (`0007`, nullable for `SingleDocument` jobs) | `CHECK (discovered >= 0)`<br>`CHECK (processed >= 0)`<br>`CHECK (skipped >= 0)`<br>`CHECK (failed >= 0)`<br>`CHECK (deleted >= 0)`<br>`CHECK (embedding_calls >= 0)`<br>`CHECK (retry_count >= 0)` (`0013`)<br>`CONSTRAINT ck_knowledge_ingestion_jobs_status CHECK (status IN ('Queued', 'Running', 'Completed', 'Failed', 'DeadLettered'))` (`0013`) | `ux_knowledge_ingestion_jobs_active_source` (partial unique `btree (source) WHERE status IN ('Queued', 'Running') AND kind <> 'SingleDocument'`, `0001` redefined in `0007`)<br>`ix_knowledge_ingestion_jobs_status_requested_at` (`btree (status, requested_at)`, `0001`) | `0001`, `0002`, `0007`, `0013` |
| **`retrieval.chunks`** | Retrieval | `ChunkProjection` (Read/Search Projection) | `id` (`uuid`) | **Decision X1 Logical Ref (NO SQL FK):** `document_id` → `knowledge.documents(id)` *(nullable since `0015` for code/api_contract)*<br>**Outbox Logical Ref (NO SQL FK):** `source_entity_id` → `knowledge.documents(id)` (`source_context='knowledge'`), `software_knowledge.code_units(id)` (`source_context='code'`, `0015`), or `software_knowledge.api_contracts(id)` (`source_context='api_contract'`, `0017`) | `UNIQUE (document_id, ordinal)`<br>`CHECK (cardinality(allowed_principals) > 0)`<br>`CHECK (token_count >= 0)`<br>`CONSTRAINT chk_retrieval_chunks_knowledge_document_id CHECK (source_context <> 'knowledge' OR document_id IS NOT NULL)` (`0015`)<br>**Generated Column:** `tsv tsvector GENERATED ALWAYS AS (to_tsvector(fts_config, content)) STORED` | `ix_retrieval_chunks_document_id` (`btree (document_id)`, `0001`)<br>`ix_retrieval_chunks_tsv_gin` (`GIN (tsv)`, `0001`)<br>`ix_retrieval_chunks_allowed_principals_gin` (`GIN (allowed_principals)`, `0001`)<br>`ix_retrieval_chunks_document_type_current` (`btree (document_type, is_current_revision)`, `0003`)<br>`ix_retrieval_chunks_docs_hnsw` (partial expression `HNSW ((embedding::vector(1024)) vector_cosine_ops) WHERE index_profile = 'docs' AND vector_dims(embedding) = 1024`, `0006`)<br>`ix_retrieval_chunks_source_identity` (`btree (source_context, source_entity_id)`, `0015`)<br>`ix_retrieval_chunks_code_hnsw` (partial expression `HNSW ((embedding::vector(768)) vector_cosine_ops) WHERE index_profile = 'code' AND vector_dims(embedding) = 768`, `0015`)<br>`ix_retrieval_chunks_api_specs_hnsw` (partial expression `HNSW ((embedding::vector(768)) vector_cosine_ops) WHERE index_profile = 'api_specs' AND vector_dims(embedding) = 768`, `0017`) | `0001`, `0003`, `0006`, `0015`, `0017` |
| **`retrieval.document_metadata`** | Retrieval | `DocumentMetadataProjection` (Read/Search Projection) | `document_id` (`uuid`) | **Decision X1 Logical Ref (NO SQL FK):** `document_id` → `knowledge.documents(id)` | `CHECK (cardinality(allowed_principals) > 0)` | `ix_retrieval_document_metadata_gin` (`GIN (metadata)`, `0006`)<br>`ix_retrieval_document_metadata_allowed_principals_gin` (`GIN (allowed_principals)`, `0006`)<br>`ix_retrieval_document_metadata_type_current` (`btree (document_type, is_current_revision)`, `0006`)<br>`ix_retrieval_document_metadata_source` (`btree (source)`, `0006`) | `0006` |
| **`retrieval.code_repository_acls`** | Retrieval | Code Repository ACL Projection (Outbox Guard) | `repository_id` (`uuid`) | **Outbox Logical Ref (NO SQL FK):** `repository_id` → `software_knowledge.code_repositories(id)` | `CHECK (acl_version >= 1)` | *(PK only)* | `0015` |
| **`retrieval.api_contract_acls`** | Retrieval | API Contract ACL & Tombstone Projection (Outbox Guard) | `api_contract_id` (`uuid`) | **Outbox Logical Ref (NO SQL FK):** `api_contract_id` → `software_knowledge.api_contracts(id)` | `CHECK (acl_version >= 1)` | *(PK only)* | `0017` |
| **`conversation.conversations`** | Conversation | `Conversation` (Aggregate Root) | `id` (`uuid`) | *(none)* | *(PK only)* | `ix_conversation_conversations_owner_updated` (`btree (owner_principal, updated_at DESC)`, `0006`) | `0006` |
| **`conversation.messages`** | Conversation | `Message` (Child Entity of `Conversation`) | `id` (`uuid`) | **SQL FK:** `conversation_id` → `conversation.conversations(id)` (`ON DELETE CASCADE`) | *(PK only)* | `ix_conversation_messages_conversation_created` (`btree (conversation_id, created_at)`, `0006`) | `0006` |
| **`conversation.message_citations`** | Conversation | `Citation` (Value Object persisted under `Message`) | `id` (`uuid`) | **SQL FK:** `message_id` → `conversation.messages(id)` (`ON DELETE CASCADE`)<br>**Logical Ref (NO SQL FK):** `chunk_id` → `retrieval.chunks(id)`<br>**Logical Ref (NO SQL FK):** `document_id` → `knowledge.documents(id)` | *(PK only)* | `ix_conversation_message_citations_message_id` (`btree (message_id)`, `0006`) | `0006` |
| **`conversation.message_feedback`** | Conversation | `MessageFeedback` (User rating under `Message`) | `id` (`uuid`) | **SQL FK:** `message_id` → `conversation.messages(id)` (`ON DELETE CASCADE`) | `UNIQUE (message_id, user_principal)`<br>`CHECK (rating IN ('ThumbsUp', 'ThumbsDown'))` | `ix_message_feedback_message_id` (`btree (message_id)`, `0011`) | `0011` |
| **`workflow.workflow_runs`** | Workflow | `WorkflowRun` (Aggregate Root) | `id` (`uuid`) | **Logical Ref (NO SQL FK):** `conversation_id` → `conversation.conversations(id)`<br>**Logical Array Ref (NO SQL FK):** `involved_document_ids[]` → `knowledge.documents(id)` | `CHECK (status IN ('Running', 'WaitingForApproval', 'Completed', 'Failed', 'Cancelled'))` | `ix_workflow_runs_conversation_id` (`btree (conversation_id)`, `0009`)<br>`ix_workflow_runs_active_updated_at` (partial `btree (updated_at ASC) WHERE status IN ('Running', 'WaitingForApproval')`, `0024`) | `0009`, `0024` |
| **`workflow.workflow_steps`** | Workflow | `WorkflowStep` (Child Entity of `WorkflowRun`) | `id` (`uuid`) | **SQL FK:** `workflow_run_id` → `workflow.workflow_runs(id)` (`ON DELETE CASCADE`) | `UNIQUE (workflow_run_id, ordinal)`<br>`CHECK (ordinal >= 0)`<br>`CHECK (status IN ('Pending', 'Running', 'Completed', 'Failed', 'Skipped'))` | `ix_workflow_steps_workflow_run_id` (`btree (workflow_run_id)`, `0009`) | `0009` |
| **`workflow.approval_requests`** | Workflow | `ApprovalRequest` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `workflow_run_id` → `workflow.workflow_runs(id)` (`ON DELETE CASCADE`)<br>**Logical Array Ref (NO SQL FK):** `involved_document_ids[]` → `knowledge.documents(id)` | `CONSTRAINT uq_approval_requests_idempotency_key UNIQUE (idempotency_key)`<br>`CHECK (status IN ('Pending', 'ReconfirmationRequired', 'DispatchPending', 'AwaitingReauthorization', 'Executed', 'Rejected', 'Expired', 'Failed'))` | `ix_workflow_approval_requests_workflow_run_id` (`btree (workflow_run_id)`, `0009`)<br>`ix_workflow_approval_requests_status_expires_at` (`btree (status, expires_at)`, `0009`)<br>`ix_approval_requests_status_updated_at` (`btree (status_updated_at ASC, id ASC)`, `0024`) | `0009`, `0022`, `0023`, `0024` |
| **`audit.audit_entries`** | Audit | `AuditEntry` (Append-Only Hash Chain Root) | `sequence_number` (`bigint`) | **Logical Ref (NO SQL FK):** `source_event_id` → `hemou_meta.outbox_messages(event_id)` *(NULL on Genesis & RetentionPayloadPurged)* | `UNIQUE (id)`<br>`UNIQUE (source_event_id)`<br>**Triggers (`0010`):** `trg_audit_entries_no_update_delete` (`BEFORE UPDATE OR DELETE`), `trg_audit_entries_no_truncate` (`BEFORE TRUNCATE`) → `audit.prevent_audit_entry_mutation()`<br>**Genesis Row:** seeded at `sequence_number = 0` | `ix_audit_entries_occurred_at` (`btree (occurred_at DESC)`, `0010`)<br>`ix_audit_entries_actor_principal` (`btree (actor_principal)`, `0010`)<br>`ix_audit_entries_action_type` (`btree (action_type)`, `0010`) | `0010` |
| **`audit.audit_payloads`** | Audit | `AuditPayload` (Retention-Managed Redacted Payload) | `audit_entry_id` (`uuid`) | **SQL FK:** `audit_entry_id` → `audit.audit_entries(id)` (`NO ACTION`) | *(PK + FK only; rows deleted independently on retention expiry)* | `ix_audit_payloads_expires_at` (`btree (expires_at)`, `0010`) | `0010` |
| **`evaluation.eval_runs`** | Evaluation | `EvalRun` (Aggregate Root) | `id` (`uuid`) | *(none)* | `CHECK (mode IN ('Smoke', 'Full'))`<br>`CHECK (status IN ('Running', 'Completed', 'Failed'))` | `ix_eval_runs_run_at` (`btree (run_at DESC)`, `0011`) | `0011` |
| **`evaluation.eval_results`** | Evaluation | `EvalResult` (Child Entity of `EvalRun`) | `id` (`uuid`) | **SQL FK:** `eval_run_id` → `evaluation.eval_runs(id)` (`ON DELETE CASCADE`) | `UNIQUE (eval_run_id, question_id)` | `ix_eval_results_eval_run_id` (`btree (eval_run_id)`, `0011`) | `0011` |
| **`software_knowledge.code_repositories`** | SoftwareKnowledge | `CodeRepositoryEntity` (Aggregate Root) | `id` (`uuid`) | *(referenced by `code_snapshots`, `code_units`, `code_symbols`, `api_contracts`, `node_assertions`, `graph_edges`, and logically by `graph_slices`)* | `UNIQUE (name)`<br>`CHECK (last_synced_commit_sha IS NULL OR last_synced_commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$')`<br>`CHECK (acl_hash ~ '^[0-9a-f]{64}$')`<br>`CHECK (cardinality(allowed_principals) > 0)`<br>`CHECK (acl_version >= 1)` | `ix_code_repositories_allowed_principals_gin` (`GIN (allowed_principals)`, `0014`) | `0014` |
| **`software_knowledge.code_snapshots`** | SoftwareKnowledge | Commit Snapshot Catalog (Dapper) | `(repository_id, commit_sha, relative_path)` | **SQL FK:** `repository_id` → `software_knowledge.code_repositories(id)` (`ON DELETE NO ACTION`) | `CHECK (commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$')`<br>`CHECK (blob_hash ~ '^[0-9a-f]{64}$')`<br>`CHECK (line_count >= 0)` | *(Composite PK only)* | `0014` |
| **`software_knowledge.code_units`** | SoftwareKnowledge | `CodeUnitEntity` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `repository_id` → `software_knowledge.code_repositories(id)` (`ON DELETE CASCADE`) | `UNIQUE (repository_id, relative_path)`<br>`CHECK (file_hash ~ '^[0-9a-f]{64}$')`<br>`CHECK (commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$')`<br>`CHECK (line_count >= 0)`<br>`CHECK (cardinality(allowed_principals) > 0)` | `ix_code_units_repository_id` (`btree (repository_id)`, `0014`)<br>`ix_code_units_allowed_principals_gin` (`GIN (allowed_principals)`, `0014`) | `0014` |
| **`software_knowledge.code_symbols`** | SoftwareKnowledge | `CodeSymbolEntity` (Child Entity of `CodeUnitEntity`) | `id` (`uuid`) | **SQL FK:** `code_unit_id` → `software_knowledge.code_units(id)` (`ON DELETE CASCADE`)<br>**SQL FK:** `repository_id` → `software_knowledge.code_repositories(id)` (`ON DELETE CASCADE`) | `CHECK (start_line >= 1)`<br>`CHECK (end_line >= start_line)`<br>`CHECK (cardinality(allowed_principals) > 0)` | `ix_code_symbols_code_unit_id` (`btree (code_unit_id)`, `0014`)<br>`ix_code_symbols_repository_id` (`btree (repository_id)`, `0014`)<br>`ix_code_symbols_fqn_trgm` (`GIN (fully_qualified_name gin_trgm_ops)`, `0014`)<br>`ix_code_symbols_allowed_principals_gin` (`GIN (allowed_principals)`, `0014`) | `0014` |
| **`software_knowledge.api_contracts`** | SoftwareKnowledge | `ApiContractEntity` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `repository_id` → `software_knowledge.code_repositories(id)` (`ON DELETE CASCADE`, nullable) | `CONSTRAINT uq_api_contracts_repository_path UNIQUE NULLS NOT DISTINCT (repository_id, relative_path)`<br>`CHECK (length(btrim(source_name)) > 0)`<br>`CHECK (length(btrim(relative_path)) > 0)`<br>`CHECK (contract_kind IN ('OpenApi', 'AsyncApi', 'Protobuf'))`<br>`CHECK (commit_sha IS NULL OR commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$')`<br>`CHECK (file_hash ~ '^[0-9a-f]{64}$')`<br>`CHECK (dependency_fingerprint ~ '^[0-9a-f]{64}$')`<br>`CHECK (cardinality(allowed_principals) > 0)`<br>`CHECK (acl_version >= 1)` | `ix_api_contracts_repository_id` (`btree (repository_id)`, `0016`)<br>`ix_api_contracts_allowed_principals_gin` (`GIN (allowed_principals)`, `0016`) | `0016` |
| **`software_knowledge.api_operations`** | SoftwareKnowledge | `ApiOperationEntity` (Child Entity of `ApiContractEntity`) | `id` (`uuid`) | **SQL FK:** `api_contract_id` → `software_knowledge.api_contracts(id)` (`ON DELETE CASCADE`) | `CONSTRAINT uq_api_operations_contract_identifier UNIQUE (api_contract_id, identifier)`<br>`CHECK (operation_kind IN ('HttpEndpoint', 'AsyncChannel', 'RpcMethod', 'MessageSchema'))`<br>`CHECK (length(btrim(identifier)) > 0)`<br>`CHECK (cardinality(allowed_principals) > 0)` | `ix_api_operations_kind` (`btree (operation_kind)`, `0016`)<br>`ix_api_operations_allowed_principals_gin` (`GIN (allowed_principals)`, `0016`) | `0016` |
| **`software_knowledge.service_nodes`** | SoftwareKnowledge | Canonical Graph Node Identity (`DapperServiceGraphRepository`) | `id` (`uuid`) | *(referenced by `node_assertions.node_id` and `graph_edges.{from_node_id, to_node_id}`)* | `CONSTRAINT uq_service_nodes_canonical_key UNIQUE (canonical_key)`<br>`CHECK (length(btrim(canonical_key)) > 0)`<br>`CHECK (node_kind IN ('Service', 'Endpoint', 'Channel', 'EventMessage', 'Schema', 'DataStore'))` | `ix_service_nodes_canonical_key_lower` (`btree (lower(canonical_key))`, `0019`) | `0018`, `0019` |
| **`software_knowledge.node_assertions`** | SoftwareKnowledge | Per-Repository Node Facts (`RepositoryGraphSlice` via Dapper) | `id` (`uuid`) | **SQL FK:** `node_id` → `software_knowledge.service_nodes(id)` (`ON DELETE CASCADE`)<br>**SQL FK:** `repository_id` → `software_knowledge.code_repositories(id)` (`ON DELETE CASCADE`) | `CONSTRAINT uq_node_assertions_node_repository UNIQUE (node_id, repository_id)`<br>`CHECK (commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$')`<br>`CHECK (length(btrim(display_name)) > 0)`<br>`CHECK (evidence_file_path IS NULL OR length(btrim(evidence_file_path)) > 0)`<br>`CHECK (evidence_start_line IS NULL OR evidence_start_line >= 1)`<br>`CHECK (provenance IN ('declared', 'inferred', 'unresolved'))`<br>`CHECK (confidence >= 0 AND confidence <= 1)`<br>`CHECK (cardinality(allowed_principals) > 0)`<br>`CHECK (acl_version >= 1)`<br>`CONSTRAINT ck_node_assertions_line_range CHECK ((evidence_start_line IS NULL AND evidence_end_line IS NULL) OR (evidence_file_path IS NOT NULL AND evidence_start_line IS NOT NULL AND evidence_end_line >= evidence_start_line))` | `ix_node_assertions_allowed_principals_gin` (`GIN (allowed_principals)`, `0018`)<br>`ix_node_assertions_repository_id` (`btree (repository_id)`, `0019`)<br>`ix_node_assertions_display_name_lower` (`btree (lower(display_name))`, `0019`) | `0018`, `0019` |
| **`software_knowledge.graph_edges`** | SoftwareKnowledge | Per-Repository Directed Dependency Edges (`RepositoryGraphSlice` via Dapper) | `id` (`uuid`) | **SQL FK:** `from_node_id` → `software_knowledge.service_nodes(id)` (`ON DELETE CASCADE`)<br>**SQL FK:** `to_node_id` → `software_knowledge.service_nodes(id)` (`ON DELETE CASCADE`)<br>**SQL FK:** `repository_id` → `software_knowledge.code_repositories(id)` (`ON DELETE CASCADE`) | `CONSTRAINT uq_graph_edges_identity UNIQUE (from_node_id, to_node_id, edge_kind, protocol, repository_id)`<br>`CHECK (edge_kind IN ('Calls', 'Publishes', 'Consumes', 'OwnsEndpoint', 'OwnsSchema', 'UsesPayloadSchema', 'ReadsWrites'))`<br>`CHECK (protocol IN ('http', 'grpc', 'amqp', 'kafka', 'sql', 'other'))`<br>`CHECK (commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$')`<br>`CHECK (length(btrim(evidence_file_path)) > 0)`<br>`CHECK (evidence_start_line >= 1)`<br>`CHECK (provenance IN ('declared', 'inferred', 'unresolved'))`<br>`CHECK (confidence >= 0 AND confidence <= 1)`<br>`CHECK (cardinality(allowed_principals) > 0)`<br>`CHECK (acl_version >= 1)`<br>`CONSTRAINT ck_graph_edges_no_self_loop CHECK (from_node_id <> to_node_id)`<br>`CONSTRAINT ck_graph_edges_line_range CHECK (evidence_end_line >= evidence_start_line)` | `ix_graph_edges_allowed_principals_gin` (`GIN (allowed_principals)`, `0018`)<br>`ix_graph_edges_from_node_id` (`btree (from_node_id)`, `0019`)<br>`ix_graph_edges_to_node_id` (`btree (to_node_id)`, `0019`)<br>`ix_graph_edges_repository_id` (`btree (repository_id)`, `0019`) | `0018`, `0019` |
| **`software_knowledge.graph_slices`** | SoftwareKnowledge | Repository Graph Slice Monotonic Guard & Tombstone (Dapper) | `repository_id` (`uuid`) | **Logical Ref (NO SQL FK):** `repository_id` → `software_knowledge.code_repositories(id)` *(no FK so removal tombstone survives repository delete)* | `CHECK (commit_sha IS NULL OR commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$')`<br>`CHECK (acl_version >= 1)`<br>`CHECK (node_count >= 0)`<br>`CHECK (edge_count >= 0)` | *(PK only)* | `0019` |
| **`identity.data_subject_requests`** | Identity & Access | `DataSubjectRequest` (Aggregate Root) | `id` (`uuid`) | *(none — coordinates cross-context erasure via `UserDataDeletionRequestedV1` outbox event)* | `CHECK (request_type IN ('Export', 'Delete'))`<br>`CHECK (status IN ('Pending', 'InProgress', 'Completed', 'Failed'))` | `ix_identity_data_subject_requests_subject_id` (`btree (subject_id, requested_at_utc DESC)`, `0020`) | `0020` |
| **`hemou_meta.schemaversions`** | Infrastructure (DbUp) | DbUp PostgreSQL Journal | `schemaversionsid` (`serial`) | *(none)* | `NOT NULL` on `scriptname`, `applied` | *(PK only)* | `DbMigrationRunner.cs` |
| **`hemou_meta.outbox_messages`** | Infrastructure (Outbox) | `OutboxMessageRecord` (Transactional Outbox) | `id` (`bigserial`) | *(referenced logically by `outbox_consumer_dedupe.event_id` and `audit_entries.source_event_id`)* | `UNIQUE (event_id)` | `ix_outbox_messages_unprocessed` (partial `btree (occurred_at, id) WHERE processed_at IS NULL`, `0010`) | `0010` |
| **`hemou_meta.outbox_consumer_dedupe`** | Infrastructure (Outbox) | Consumer Idempotency Ledger | `(consumer_name, event_id)` (`text`, `uuid`) | **Logical Ref (NO SQL FK):** `event_id` → `hemou_meta.outbox_messages(event_id)` | *(Composite PK only)* | *(Composite PK only)* | `0010` |
| **`hemou_meta.admin_sources`** | Infrastructure (Admin) | Admin Source Override (`AdminConfigurationRepository`) | `name` (`text`) | *(none; `index_profile` merges with appsettings baseline)* | `CHECK (cardinality(allowed_principals) > 0)`<br>`CONSTRAINT ck_admin_sources_data_classification CHECK (data_classification IN ('Public', 'Internal', 'Confidential', 'Restricted'))` (`0021`) | *(PK only)* | `0012`, `0021` |
| **`hemou_meta.admin_formats`** | Infrastructure (Admin) | Admin File Format Override (`AdminConfigurationRepository`) | `name` (`text`) | *(none)* | `CHECK (cardinality(extensions) > 0)`<br>`CHECK (cardinality(mime_types) > 0)`<br>`CHECK (max_bytes IS NULL OR max_bytes > 0)` | *(PK only)* | `0012` |
| **`hemou_meta.admin_document_types`** | Infrastructure (Admin) | Admin Document Type Override (`AdminConfigurationRepository`) | `name` (`text`) | *(none)* | *(PK only)* | *(PK only)* | `0012`, `0025` |
| **`hemou_meta.admin_templates`** | Infrastructure (Admin) | Admin Zone Template Override (`AdminConfigurationRepository`) | `id` (`text`) | *(none; `document_type` merges with appsettings baseline)* | *(PK only)* | *(PK only)* | `0012` |
| **`hemou_meta.admin_index_profiles`** | Infrastructure (Admin) | Admin Index Profile Override (`AdminConfigurationRepository`) | `name` (`text`) | **SQL FK:** `embedding_provider_id` → `hemou_meta.admin_ai_providers(id)` (`ON DELETE RESTRICT`, `0021`)<br>**SQL FK:** `extraction_provider_id` → `hemou_meta.admin_ai_providers(id)` (`ON DELETE RESTRICT`, `0021`)<br>**SQL FK:** `ocr_provider_id` → `hemou_meta.admin_ai_providers(id)` (`ON DELETE RESTRICT`, `0021`) | `CHECK (embedding_dimensions BETWEEN 64 AND 4096)`<br>`CHECK (target_tokens > 0)`<br>`CHECK (max_tokens >= target_tokens)`<br>`CHECK (overlap_tokens >= 0 AND overlap_tokens < target_tokens)` | *(PK only)* | `0012`, `0021` |
| **`hemou_meta.admin_ai_providers`** | Infrastructure (Admin) | Admin AI Provider Override (`AdminConfigurationRepository`) | `id` (`text`) | *(referenced by `admin_index_profiles.{embedding_provider_id, extraction_provider_id, ocr_provider_id}` `ON DELETE RESTRICT`, `0021`)* | `CONSTRAINT ck_admin_ai_providers_auth_scheme CHECK (auth_scheme IN ('none', 'bearer', 'api-key', 'custom-header'))` (`0021`)<br>`CONSTRAINT ck_admin_ai_providers_embedding_dimensions CHECK (embedding_dimensions IS NULL OR embedding_dimensions BETWEEN 64 AND 4096)` (`0021`)<br>`CONSTRAINT ck_admin_ai_providers_max_rpm CHECK (max_requests_per_minute IS NULL OR max_requests_per_minute > 0)` (`0021`)<br>`CONSTRAINT ck_admin_ai_providers_max_tpd CHECK (max_tokens_per_day IS NULL OR max_tokens_per_day > 0)` (`0021`)<br>`CONSTRAINT ck_admin_ai_providers_secret_ref_format CHECK (secret_ref IS NULL OR (secret_ref ~ '^(env|file):[A-Za-z0-9_.\-/]{1,120}$' AND secret_ref NOT LIKE '%..%'))` (`0021`) | *(PK only)* | `0012`, `0021` |
| **`hemou_meta.admin_settings`** | Infrastructure (Admin) | Singleton Admin Settings (`AdminConfigurationRepository`) | `id` (`int`) | *(none)* | `CHECK (id = 1)`<br>`CHECK (max_upload_bytes > 0)`<br>`CHECK (worker_timeout_seconds > 0)`<br>`CHECK (worker_memory_mb >= 64)`<br>`CHECK (retrieval_cache_ttl_seconds > 0)` | *(PK only)* | `0012` |
| **`hemou_meta.retrieval_cache_state`** | Infrastructure (Backplane) | Singleton Cache Epoch State (`PostgresRetrievalCacheEpochStore`) | `id` (`int`) | *(none)* | `CHECK (id = 1)` | *(PK only)* | `0022` |

### 3.2 Relationship Matrix (Enforced SQL FKs vs. Logical Cross-Context References)

| Child Table.Column | Parent Table.Column | Enforcement | Delete Rule / Deferrability / Sync Semantics | Migration |
| :--- | :--- | :--- | :--- | :---: |
| `knowledge.documents.blob_hash` | `knowledge.blobs.hash` | Enforced SQL FK | `ON DELETE NO ACTION` | `0001` |
| `knowledge.documents.revision_group_id` | `knowledge.revision_groups.id` | Enforced SQL FK | `ON DELETE SET NULL` | `0003` |
| `knowledge.revision_groups.current_document_id` | `knowledge.documents.id` | Enforced SQL FK | `ON DELETE SET NULL DEFERRABLE INITIALLY DEFERRED` | `0003` |
| `knowledge.documents.parent_document_id` | `knowledge.documents.id` | Enforced SQL FK | `ON DELETE SET NULL` *(archive/email attachment parent lineage; recursive ancestor ACL checks on reads & cascading ACL propagation on updates)* | `0013` |
| `knowledge.extracted_fields.document_id` | `knowledge.documents.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0003` |
| `knowledge.review_items.document_id` | `knowledge.documents.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0003` |
| `conversation.messages.conversation_id` | `conversation.conversations.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0006` |
| `conversation.message_citations.message_id` | `conversation.messages.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0006` |
| `conversation.message_feedback.message_id` | `conversation.messages.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0011` |
| `workflow.workflow_steps.workflow_run_id` | `workflow.workflow_runs.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0009` |
| `workflow.approval_requests.workflow_run_id` | `workflow.workflow_runs.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0009` |
| `audit.audit_payloads.audit_entry_id` | `audit.audit_entries.id` | Enforced SQL FK | `ON DELETE NO ACTION` *(references `UNIQUE (id)`; `audit_entries` is append-only; payloads purge independently on `expires_at`)* | `0010` |
| `evaluation.eval_results.eval_run_id` | `evaluation.eval_runs.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0011` |
| `software_knowledge.code_snapshots.repository_id` | `software_knowledge.code_repositories.id` | Enforced SQL FK | `ON DELETE NO ACTION` *(preserves immutable commit snapshots for historical citations)* | `0014` |
| `software_knowledge.code_units.repository_id` | `software_knowledge.code_repositories.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0014` |
| `software_knowledge.code_symbols.code_unit_id` | `software_knowledge.code_units.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0014` |
| `software_knowledge.code_symbols.repository_id` | `software_knowledge.code_repositories.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0014` |
| `software_knowledge.api_contracts.repository_id` | `software_knowledge.code_repositories.id` | Enforced SQL FK | `ON DELETE CASCADE` *(nullable for non-repo contracts; `UNIQUE NULLS NOT DISTINCT (repository_id, relative_path)`)* | `0016` |
| `software_knowledge.api_operations.api_contract_id` | `software_knowledge.api_contracts.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0016` |
| `software_knowledge.node_assertions.node_id` | `software_knowledge.service_nodes.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0018` |
| `software_knowledge.node_assertions.repository_id` | `software_knowledge.code_repositories.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0018` |
| `software_knowledge.graph_edges.from_node_id` | `software_knowledge.service_nodes.id` | Enforced SQL FK | `ON DELETE CASCADE` *(with `ck_graph_edges_no_self_loop`)* | `0018` |
| `software_knowledge.graph_edges.to_node_id` | `software_knowledge.service_nodes.id` | Enforced SQL FK | `ON DELETE CASCADE` *(with `ck_graph_edges_no_self_loop`)* | `0018` |
| `software_knowledge.graph_edges.repository_id` | `software_knowledge.code_repositories.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0018` |
| `hemou_meta.admin_index_profiles.embedding_provider_id` | `hemou_meta.admin_ai_providers.id` | Enforced SQL FK | `ON DELETE RESTRICT` *(blocks deleting a provider bound to an index profile's embedding stage)* | `0021` |
| `hemou_meta.admin_index_profiles.extraction_provider_id` | `hemou_meta.admin_ai_providers.id` | Enforced SQL FK | `ON DELETE RESTRICT` *(blocks deleting a provider bound to an index profile's extraction/classification stage)* | `0021` |
| `hemou_meta.admin_index_profiles.ocr_provider_id` | `hemou_meta.admin_ai_providers.id` | Enforced SQL FK | `ON DELETE RESTRICT` *(blocks deleting a provider bound to an index profile's OCR stage)* | `0021` |
| `software_knowledge.graph_slices.repository_id` | `software_knowledge.code_repositories.id` | **Logical Slice Guard Ref (NO SQL FK)** | Intentionally has no FK so a durable removal tombstone (`is_deleted = true`, monotonic `acl_version`) survives repository deletion and prevents late stale rebuilds from resurrecting a deleted slice (`DapperServiceGraphRepository`) | `0019` |
| `knowledge.ingestion_jobs.target_document_id` | `knowledge.documents.id` | **Logical Target Ref (NO SQL FK)** | Nullable pointer for `SingleDocument` upload/reprocess jobs; no FK so job history survives document deletion | `0007` |
| `retrieval.chunks.document_id` | `knowledge.documents.id` | **Decision X1 Logical Ref (NO SQL FK)** | Explicit `DELETE FROM retrieval.chunks WHERE document_id = @document_id` inside same UoW (`PostgresRetrievalProjectionWriter`); nullable for `source_context <> 'knowledge'` (`0015`) | `0001`, `0015` |
| `retrieval.document_metadata.document_id` | `knowledge.documents.id` | **Decision X1 Logical Ref (NO SQL FK)** | Explicit `INSERT ... ON CONFLICT (document_id) DO UPDATE` / `DELETE` inside same UoW (`PostgresRetrievalProjectionWriter`); one-time idempotent backfill in `0006` | `0006` |
| `retrieval.chunks.source_entity_id` | `software_knowledge.code_units.id` *(or `knowledge.documents.id`)* | **Outbox Logical Ref (NO SQL FK)** | Context-neutral identity paired with `source_context = 'code'` (`code_units.id`; `'knowledge'` mirrors `documents.id`); synced asynchronously by `CodeKnowledgeOutboxConsumer` (`CodeUnitIndexedV1`, `CodeUnitRemovedV1`, `RepositoryAclChangedV1`) or `PostgresCodeProjectionWriter` | `0015` |
| `retrieval.code_repository_acls.repository_id` | `software_knowledge.code_repositories.id` | **Outbox Logical Ref (NO SQL FK)** | Monotonic `acl_version` projection updated via `INSERT ... ON CONFLICT DO UPDATE WHERE acl_version < EXCLUDED.acl_version` + `SELECT ... FOR UPDATE` in `CodeKnowledgeOutboxConsumer` so out-of-order events can never restore revoked principals | `0015` |
| `retrieval.chunks.source_entity_id` | `software_knowledge.api_contracts.id` | **Outbox Logical Ref (NO SQL FK)** | Context-neutral identity paired with `source_context = 'api_contract'` and `api_locator` JSONB (`StoredApiLocator`); one chunk per operation projected asynchronously by `ApiContractsOutboxConsumer` (`ApiContractIndexedV1`, `ApiContractRemovedV1`, `ApiContractAclChangedV1`) | `0017` |
| `retrieval.api_contract_acls.api_contract_id` | `software_knowledge.api_contracts.id` | **Outbox Logical Ref (NO SQL FK)** | Monotonic `acl_version` + durable `is_deleted` tombstone guard serialized under per-contract advisory locks (`pg_advisory_xact_lock`) in `ApiContractsOutboxConsumer` so delayed index events can never downgrade ACLs or resurrect deleted contracts | `0017` |
| `conversation.message_citations.chunk_id` | `retrieval.chunks.id` | **Logical Citation Ref (NO SQL FK)** | Verified via `CompositeCitationAclVerifier` (`PostgresChunkAclVerifier`) on every history read and prompt assembly; no FK so re-indexing/deletion never breaks historical transcripts | `0006` |
| `conversation.message_citations.chunk_id` | `software_knowledge.graph_edges.id` | **Logical GraphRAG Citation Ref (NO SQL FK)** | For GraphRAG citations (`locator.graphSeedNodeId` JSONB), `chunk_id` stores the `graph_edges.id` and is re-verified via `CompositeCitationAclVerifier` → `IServiceGraphReadService.FilterAuthorizedEdgeIdsAsync` (checking edge ACL, live repository ACL, and authorized assertions on both endpoints) | `0018` *(reuses `0006` column)* |
| `conversation.message_citations.document_id` | `knowledge.documents.id` | **Logical Citation Ref (NO SQL FK)** | Cross-context snapshot pointer paired with `locator` JSONB and `quote_snippet`; no cross-schema FK | `0006` |
| `workflow.workflow_runs.conversation_id` | `conversation.conversations.id` | **Logical Conversation Ref (NO SQL FK)** | Links a workflow run back to its initiating chat conversation without cross-schema coupling | `0009` |
| `workflow.workflow_runs.involved_document_ids[]` | `knowledge.documents.id` | **Logical Array Ref (NO SQL FK)** | Array of grounded document IDs re-checked via `IDocumentAclChecker` on workflow/approval read surfaces (`DapperApprovalReadStore`) | `0009` |
| `workflow.approval_requests.involved_document_ids[]` | `knowledge.documents.id` | **Logical Array Ref (NO SQL FK)** | Copied onto each approval gate so `DecideApprovalHandler`, `DapperApprovalReadStore`, and SSE stream replay enforce document ACLs without cross-schema joins | `0009` |
| `hemou_meta.outbox_consumer_dedupe.event_id` | `hemou_meta.outbox_messages.event_id` | **Logical Dedupe Ref (NO SQL FK)** | Idempotency ledger (`INSERT ... ON CONFLICT (consumer_name, event_id) DO NOTHING`); survives outbox pruning | `0010` |
| `audit.audit_entries.source_event_id` | `hemou_meta.outbox_messages.event_id` | **Logical Outbox Ref (NO SQL FK)** | Cross-schema provenance pointer (`NULL` on `Genesis` & `RetentionPayloadPurged`; `UNIQUE` prevents duplicate audit entries per event without coupling `audit` to `hemou_meta`) | `0010` |

---

## 4. Bounded-Context Isolation, Concurrency Locks & HNSW Indexing

### 4.1 Bounded-Context Isolation & Decision X1 Same-UoW Synchronization
- **Zero Cross-Schema Foreign Keys:** Neither `retrieval.chunks.{document_id, source_entity_id}`, `retrieval.document_metadata.document_id`, `retrieval.code_repository_acls.repository_id`, `retrieval.api_contract_acls.api_contract_id`, `conversation.message_citations.{chunk_id, document_id}`, `workflow.workflow_runs.{conversation_id, involved_document_ids}`, `workflow.approval_requests.involved_document_ids`, `audit.audit_entries.source_event_id`, nor `identity.data_subject_requests` carries a cross-schema SQL foreign key (Decision A-12 / Decision X1 / [ADR-0007](../adr/0007-hybrid-retrieval-and-cited-answers.md) / [ADR-0009](../adr/0009-agent-framework-workflows-and-approval-gates.md) / [ADR-0010](../adr/0010-transactional-outbox-and-hash-chained-audit.md) / [ADR-0012](../adr/0012-track-b-software-knowledge-and-ast-indexing.md) / [ADR-0013](../adr/0013-api-contract-indexing-and-query-routing.md) / [ADR-0014](../adr/0014-postgres-service-graph-and-graphrag.md) / [ADR-0015](../adr/0015-production-readiness-and-compliance.md)). This keeps `Knowledge`, `Retrieval`, `Conversation`, `Workflow`, `Audit`, `Evaluation`, `SoftwareKnowledge`, `Identity & Access`, and `hemou_meta` independently evolvable and enforceable by `Hemou.Architecture.Tests` (`PersistenceSchemaConventionTests`, including `SoftwareKnowledgeInfrastructure_ShouldContainNoRetrievalOrKnowledgeTableReferences`).
- **Single-Transaction Atomicity (`EfCoreUnitOfWork` + `IDbSession`):** Knowledge writes (EF Core `HemouWriteDbContext`) and Retrieval projection updates (`IRetrievalProjectionWriter` → `PostgresRetrievalProjectionWriter` using raw `NpgsqlCommand`) execute on the same `NpgsqlConnection` and `NpgsqlTransaction`. Any failure rolls back both schemas atomically.
- **Track B Outbox-Driven Code & API Contract Projections + Live Service Graph (`0014`–`0019`):** `SoftwareKnowledge` never writes directly to `retrieval.chunks`; instead it emits `CodeUnitIndexedV1`, `CodeUnitRemovedV1`, `RepositoryAclChangedV1`, `ApiContractIndexedV1`, `ApiContractRemovedV1`, and `ApiContractAclChangedV1` through `hemou_meta.outbox_messages`.
  - `CodeKnowledgeOutboxConsumer` (`consumer_name = 'retrieval-code-knowledge'`) deduplicates via `hemou_meta.outbox_consumer_dedupe`, guards out-of-order ACL delivery via `retrieval.code_repository_acls` (`ON CONFLICT (repository_id) DO UPDATE ... WHERE acl_version < EXCLUDED.acl_version` + `SELECT ... FOR UPDATE`), and replaces code chunks by `(source_context = 'code', source_entity_id = code_unit_id)` using `code_locator` JSONB (`StoredCodeLocator`) and `fts_config = 'simple'`.
  - `ApiContractsOutboxConsumer` (`consumer_name = 'retrieval-api-contracts'`) computes embeddings outside the transaction, acquires sorted per-contract advisory locks (`SELECT pg_advisory_xact_lock(hashtextextended('retrieval.api_contract:' || id, 0))`), deduplicates via `hemou_meta.outbox_consumer_dedupe`, guards out-of-order events and contract deletions via `retrieval.api_contract_acls` (monotonic `acl_version` + durable `is_deleted = true` tombstone with `allowed_principals = '{}'`, lifted only by a strictly newer `ApiContractIndexedV1` version), and projects one `api_specs` chunk per operation using `source_context = 'api_contract'`, `source_entity_id = api_contract_id`, `api_locator` JSONB (`StoredApiLocator`), and `fts_config = 'simple'`. ACL-only changes across code and API contracts propagate with **0 embedding calls**.
  - **PostgreSQL Service Dependency Graph & GraphRAG (`0018`–`0019` / [ADR-0014](../adr/0014-postgres-service-graph-and-graphrag.md)):** Rather than replicating a graph projection into `retrieval.*`, `Retrieval`'s `GraphRagExpander` calls `SoftwareKnowledge`'s public `IServiceGraphReadService` contract (`PostgresServiceGraphReadService`). Canonical identities live in `software_knowledge.service_nodes`, while every repository-owned fact lives in `node_assertions` and `graph_edges` with its own `allowed_principals` GIN index and `acl_version`. Bounded `WITH RECURSIVE` traversals enforce per-hop ACL checks (edge ACL + live repository ACL + authorized assertion on the target node), cycle detection, depth/node/edge caps, and transaction-local `statement_timeout`.
- **Denormalized Filter Projections (`retrieval.chunks` + `retrieval.document_metadata`):** `allowed_principals` (`text[]`, non-empty deny-by-default), `document_type` (`DEFAULT 'Generic'`), and `is_current_revision` (`DEFAULT true`) are mirrored onto both `retrieval.chunks` and `retrieval.document_metadata` (with `source`, `title`, `revision_label`, and GIN-indexed `metadata` JSONB on `document_metadata`). Hybrid search (`PostgresHybridSearchReadStore`), structured metadata queries (`PostgresMetadataQueryReadStore`), and citation ACL checks (`PostgresChunkAclVerifier`) read strictly from `retrieval.*` without joining `knowledge.documents`.
- **Replace-by-Delete & Upsert Semantics:** `PostgresRetrievalProjectionWriter.ReplaceDocumentChunksAsync` performs `DELETE FROM retrieval.chunks WHERE document_id = @document_id` followed by inserting the full new chunk set (A-30); `UpsertDocumentMetadataAsync` uses `INSERT ... ON CONFLICT (document_id) DO UPDATE`; `UpdateDocumentAclAsync` and `UpdateRevisionStatusAsync` update **both** `retrieval.chunks` and `retrieval.document_metadata` inside the same transaction.
- **Live Citation ACL Re-Verification (`conversation.message_citations`):** Historical citations retain their `chunk_id`, `document_id`, `locator` JSONB (`StoredCitationLocator`, incl. optional `graphSeedNodeId`), and `quote_snippet` without SQL FKs to `retrieval`/`knowledge`/`software_knowledge`. On every `GetConversationQuery` and `StreamChatReplyHandler` history assembly, `CompositeCitationAclVerifier` verifies chunk citations via `PostgresChunkAclVerifier` (`retrieval.chunks LEFT JOIN retrieval.document_metadata`) and verifies remaining GraphRAG edge citations (`chunk_id = graph_edges.id`) via `IServiceGraphReadService.FilterAuthorizedEdgeIdsAsync` (checking edge ACL, live repository ACL, and authorized assertions on both endpoints), redacting revoked citations and assistant turns.

### 4.2 Concurrency Locks, Fencing Tokens & Deferrable Constraints
- **Revision Identity Advisory Locks (`EfRevisionGroupRepository`):** To prevent `40P01` deadlocks when concurrent ingestion or review-decision transactions touch sibling revisions (or move a document between revision groups), `AcquireIdentityLockAsync` acquires transaction-scoped PostgreSQL advisory locks:
  ```sql
  SELECT pg_advisory_xact_lock(hashtextextended(@identityKey, 0));
  ```
  Keys (old and candidate identity keys) are acquired in **sorted ordinal order** before any `knowledge.documents` or `retrieval.*` write, and held until UoW commit/rollback ([ADR-0006](../adr/0006-layered-document-intelligence.md)).
- **Deferrable Exclusion Constraint (`0005`):** Migration `0004` initially enforced at-most-one current revision per group via a non-deferrable partial unique index (`ux_knowledge_documents_current_revision`), which could fail mid-transaction when EF Core issued `UPDATE` statements in an order that temporarily marked two siblings `is_current_revision = true` before demoting the old revision. Migration `0005` enables `btree_gist`, drops `ux_knowledge_documents_current_revision`, and replaces it with `ex_documents_single_current` (`EXCLUDE USING gist (revision_group_id WITH =) WHERE (is_current_revision AND revision_group_id IS NOT NULL) DEFERRABLE INITIALLY DEFERRED`), verified at `COMMIT`. Likewise, `knowledge.revision_groups.current_document_id` uses `DEFERRABLE INITIALLY DEFERRED` to break the circular FK cycle with `knowledge.documents.revision_group_id`.
- **Durable Queue Claiming, `lease_token` Fencing & Dead-Lettering (`EfIngestionJobRepository`, `AdminConfigurationRepository` / `0002`, `0007`, `0013`):** Workers claim queued jobs (or reclaim stale `Running` jobs whose `heartbeat_at < @staleCutoff`) using `SELECT ... FROM knowledge.ingestion_jobs ... ORDER BY requested_at FOR UPDATE SKIP LOCKED LIMIT 1` ([ADR-0005](../adr/0005-postgres-skip-locked-queue.md)). Claiming stamps a fresh `lease_token` (`uuid`, added in `0002`). Every subsequent lease renewal, transaction verification, progress counter increment, completion, and failure `UPDATE` fences on `WHERE id = @jobId AND lease_token = @leaseToken AND status = 'Running'` to prevent split-brain writes from stale workers. `TryFailAsync` increments `retry_count` and transitions poison jobs to `'DeadLettered'` when `retry_count + 1 >= MaxJobRetries` (`ck_knowledge_ingestion_jobs_status`, `0013`); admins can requeue `Failed`/`DeadLettered` jobs via `AdminConfigurationRepository.RetryJobAsync` (`SELECT ... FOR UPDATE`, resetting `status = 'Queued'`, `claimed_by`, `lease_token`, `completed_at`, `heartbeat_at`, `error_message`, and incrementing `version`). Partial unique index `ux_knowledge_ingestion_jobs_active_source` (redefined in `0007` with `WHERE status IN ('Queued', 'Running') AND kind <> 'SingleDocument'`) guarantees at most one active bulk sync job per `source` while allowing concurrent `SingleDocument` upload and reprocess jobs.
- **Archive/Email Parent Lineage & Ancestor ACL Enforcement (`0013` / [ADR-0011](../adr/0011-provider-portability-and-resilience.md)):** `knowledge.documents.parent_document_id` (`REFERENCES knowledge.documents(id) ON DELETE SET NULL`, indexed by `ix_knowledge_documents_parent_document_id`) tracks extracted ZIP/EML child lineage. Parent ACL updates propagate to every descendant's `knowledge.documents` and `retrieval.*` projections inside the same UoW, and read handlers (`ListDocumentsHandler`, `GetDocumentDetailHandler`, `GetDocumentPreviewQueryHandler`, `DownloadDocumentHandler`) recursively verify every ancestor's ACL via `WITH RECURSIVE` CTEs as defense in depth.
- **Admin Configuration Snapshot, External AI Egress Policy & Secret References (`0012`, `0021` / [ADR-0011](../adr/0011-provider-portability-and-resilience.md), [ADR-0016](../adr/0016-external-ai-ingestion-providers-and-egress-policy.md)):** Mutations to `hemou_meta.admin_*` execute via Mediator commands inside `IUnitOfWork`, enqueue `AdminChangeAuditedV1` onto `hemou_meta.outbox_messages` in the same transaction, and refresh `IAdminConfigurationSnapshotProvider` immediately post-commit (with 30 s background refresh for other instances). `hemou_meta.admin_settings` enforces singleton storage via `CHECK (id = 1)`. Migration `0021` hardens external AI ingestion routing: `admin_ai_providers.secret_ref` enforces `env:`/`file:` reference-only format (`ck_admin_ai_providers_secret_ref_format`, clearing non-conforming legacy rows to `NULL` on upgrade), `admin_sources` enforces `Public|Internal|Confidential|Restricted` data classification with default-deny `allow_external_ai_egress = false` and `pii_redaction_before_external = true`, and `admin_index_profiles` binds per-stage providers (`embedding_provider_id`, `extraction_provider_id`, `ocr_provider_id`) via `ON DELETE RESTRICT` FKs. Every routed external ingestion call persists an `ExternalAiIngestionAuditedV1` `Allowed` record into `hemou_meta.outbox_messages` **before** dispatching HTTP through the SSRF/DNS-rebinding-protected `"HemouExternalAi"` client, followed by a `Succeeded`/`Failed` outcome record.
- **Explicit Document ACL Override Audit Metadata (`0008`):** Under [ADR-0008](../adr/0008-oidc-jwt-passthrough-and-rbac.md), `Admin` does not bypass document ACLs on content reads (`404 Not Found`); explicit ACL updates record `acl_overridden`, `acl_overridden_by`, and `acl_overridden_at` on `knowledge.documents` and atomically mirror `allowed_principals` into `retrieval.chunks` and `retrieval.document_metadata` under Decision X1.
- **Atomic Approval Claim, Durable Execution Intent & Crash Recovery (`EfApprovalRequestRepository` / `0009`):** Before dispatching any write tool to `MockInternalApi`, `EfApprovalRequestRepository.TryClaimAsync` executes an atomic CAS `UPDATE workflow.approval_requests SET status = 'DispatchPending', approver_principal = ..., execution_intent_recorded_at = ..., row_version = @new_row_version WHERE id = @id AND status IN ('Pending', 'ReconfirmationRequired', 'AwaitingReauthorization') AND row_version = @expected_row_version AND payload_hash = @payload_hash` (`409` on concurrent race or stale payload). `dispatch_attempted_at` records first outbound dispatch so an expired request can never perform a first dispatch past `expires_at` while still permitting outcome reconciliation on crash recovery (`WorkflowStartupRecoveryHostedService`). Unique constraint `uq_approval_requests_idempotency_key` guarantees globally unique idempotency keys per approval request; `ix_workflow_approval_requests_status_expires_at` accelerates expiry sweeps (`ApprovalExpirySweepService`) and recovery scans ([ADR-0009](../adr/0009-agent-framework-workflows-and-approval-gates.md)).
- **Transactional Outbox & Hash-Chained Audit Serialization (`0010` / [ADR-0010](../adr/0010-transactional-outbox-and-hash-chained-audit.md)):**
  - `OutboxUnitOfWorkDecorator` flushes buffered integration events (`ON CONFLICT (event_id) DO NOTHING`) into `hemou_meta.outbox_messages` on the **same `NpgsqlTransaction`** before `CommitAsync`.
  - `OutboxDispatcherService` claims unprocessed batches via `WITH next_batch AS (SELECT id FROM hemou_meta.outbox_messages WHERE processed_at IS NULL AND attempt_count < @MaxRetryAttempts AND (claimed_until IS NULL OR claimed_until < now()) ORDER BY occurred_at ASC, id ASC LIMIT @BatchSize FOR UPDATE SKIP LOCKED) UPDATE ... SET claim_token = @ClaimToken, claimed_until = @ClaimedUntil ... RETURNING ...` (accelerated by partial index `ix_outbox_messages_unprocessed`).
  - `AuditOutboxConsumer` and `AuditRetentionWorker` serialize hash-chain appends with transaction-scoped `SELECT pg_advisory_xact_lock(600001001)` (`ChainAdvisoryLockKey`), deduplicate via `hemou_meta.outbox_consumer_dedupe (consumer_name, event_id) ON CONFLICT DO NOTHING`, and assign strictly contiguous `sequence_number = head + 1` (explicit `bigint` rather than `bigserial`, preventing rollback gaps from masking deletions) starting from the seeded genesis row (`sequence_number = 0`).
  - Append-only immutability on `audit.audit_entries` is enforced in PostgreSQL by `trg_audit_entries_no_update_delete` (`BEFORE UPDATE OR DELETE`, row-level) and `trg_audit_entries_no_truncate` (`BEFORE TRUNCATE`, statement-level) calling `audit.prevent_audit_entry_mutation()`. Redacted payloads live in `audit.audit_payloads` so `AuditRetentionWorker` can purge rows past `expires_at` (`ix_audit_payloads_expires_at`) and append a `RetentionPayloadPurged` chain entry without breaking chain verification.
- **Service Graph Slice Advisory Lock & Tombstone Guard (`DapperServiceGraphRepository` / `0018`–`0019`):** Per-repository graph rebuilds (`ReplaceSliceAsync`) and removals (`RemoveSliceAsync`) execute inside the caller's UoW transaction under a transaction-scoped advisory lock:
  ```sql
  SELECT pg_advisory_xact_lock(hashtextextended('graph-slice:' || @RepositoryId::text, 0));
  ```
  `software_knowledge.graph_slices` tracks monotonic `acl_version` and `is_deleted` tombstones (intentionally omitting a FK to `code_repositories` so tombstones survive deletion): a stale rebuild (`acl_version < stored`, or `acl_version <= stored` against a tombstone) returns `SkippedStale` without mutating `node_assertions` or `graph_edges`. Canonical `service_nodes` are upserted in sorted `canonical_key` order (`ON CONFLICT (canonical_key) DO UPDATE`) and never garbage-collected because visibility derives strictly from authorized assertions/edges ([ADR-0014](../adr/0014-postgres-service-graph-and-graphrag.md)).
- **GDPR DSR Erasure Saga, Row Locking & Audit Payload Tombstoning (`0020` / [ADR-0015](../adr/0015-production-readiness-and-compliance.md)):** `DataSubjectRequest` (`identity.data_subject_requests`) enqueues `UserDataDeletionRequestedV1` on `hemou_meta.outbox_messages` rather than mutating foreign schemas directly. Four outbox consumers execute bounded-context erasure (`ConversationDsrDeletionOutboxConsumer`, `WorkflowDsrDeletionOutboxConsumer`, `KnowledgeDsrDeletionOutboxConsumer` + `PostgresRetrievalDsrRedactor` under Decision X1, and `AuditDsrDeletionOutboxConsumer`). `AuditDsrDeletionOutboxConsumer` acquires `pg_advisory_xact_lock(600001001)`, deletes only the subject's `audit.audit_payloads` rows, and appends an `AuditPayloadTombstoned` chain entry without deleting `audit.audit_entries` envelopes so hash-chain verification stays intact. Each consumer records its step (`conversation`, `workflow`, `knowledge_retrieval`, `audit`) via `PostgresDataSubjectDeletionStepTracker.MarkStepCompletedAsync` (`SELECT status, completed_steps FROM identity.data_subject_requests WHERE id = @Id FOR UPDATE`), transitioning `status = 'Completed'` and emitting `DataSubjectDeletionCompletedV1` once all four steps complete. `DsrRetentionWorker` periodically deletes finished (`Completed`/`Failed`) DSR rows older than `DsrRecordRetentionDays`.
- **Blob Garbage Collection Locking (`BlobGarbageCollector`):** Orphans are swept in batches using `SELECT ... FROM knowledge.blobs WHERE reference_count = 0 ORDER BY updated_at LIMIT @batchSize FOR UPDATE SKIP LOCKED` before deleting rows and removing bytes from object/file storage post-commit.
- **Optimistic Concurrency Tokens:** All 10 mutable EF-mapped aggregate/entity tables carry integer/bigint concurrency tokens mapped via `.IsConcurrencyToken()` in EF Core — `version int NOT NULL DEFAULT 1` on `knowledge.{documents, revision_groups, extracted_fields, review_items, ingestion_jobs}` and `conversation.conversations`, `row_version integer NOT NULL DEFAULT 1` on `workflow.{workflow_runs, approval_requests}`, and `acl_version bigint NOT NULL DEFAULT 1` on `software_knowledge.{code_repositories, api_contracts}` (`knowledge.blobs` relies on `FOR UPDATE SKIP LOCKED`; `identity.data_subject_requests` relies on row-level `SELECT ... FOR UPDATE` in `PostgresDataSubjectDeletionStepTracker`; `audit.audit_entries` is append-only under `pg_advisory_xact_lock`; `software_knowledge.{node_assertions, graph_edges, graph_slices}` use monotonic `acl_version` checks under per-repository `pg_advisory_xact_lock`; `conversation.{messages, message_citations, message_feedback}`, `workflow.workflow_steps`, `evaluation.{eval_runs, eval_results}`, and `software_knowledge.{code_snapshots, code_units, code_symbols, api_operations, service_nodes}` carry no EF concurrency token).

### 4.3 Profile-Scoped Partial Expression HNSW Indexing (`0006`, `0015`, `0017`) & Iterative Scan
- `retrieval.chunks.embedding` remains **unfixed-dimension `vector`** (`atttypmod = -1`, verified by `ChunksEmbeddingColumn_HasNoFixedDimension_AndAcceptsDifferentVectorLengths`) so all three index profiles (`docs` 1024-dim, `code` 768-dim, and `api_specs` 768-dim) with distinct embedding models/dimensions coexist in one table.
- Migrations `0006`, `0015`, and `0017` maintain three profile-scoped **partial expression HNSW indexes** on `retrieval.chunks`:
  ```sql
  CREATE INDEX IF NOT EXISTS ix_retrieval_chunks_docs_hnsw
      ON retrieval.chunks USING hnsw ((embedding::vector(1024)) vector_cosine_ops)
      WHERE index_profile = 'docs' AND vector_dims(embedding) = 1024;

  CREATE INDEX IF NOT EXISTS ix_retrieval_chunks_code_hnsw
      ON retrieval.chunks USING hnsw ((embedding::vector(768)) vector_cosine_ops)
      WHERE index_profile = 'code' AND vector_dims(embedding) = 768;

  CREATE INDEX IF NOT EXISTS ix_retrieval_chunks_api_specs_hnsw
      ON retrieval.chunks USING hnsw ((embedding::vector(768)) vector_cosine_ops)
      WHERE index_profile = 'api_specs' AND vector_dims(embedding) = 768;
  ```
- **SQL ACL Pre-Filtering + Iterative Scan + Exact Fallback + Multi-Profile Routing:** `RuleAndLlmQueryRouter` routes each query to one or more profiles (`docs`, `code`, `api_specs`), executing each branch independently in `PostgresHybridSearchReadStore` with SQL `allowed_principals && @principals` **before** ranking, transaction-local `SET LOCAL hnsw.iterative_scan = strict_order` (with bounded `hnsw.ef_search` and `hnsw.max_scan_tuples`), exact ACL-filtered scan fallback (`SET LOCAL enable_indexscan = off; SET LOCAL enable_bitmapscan = off;`), and rank-only RRF fusion (`k = 60`) across branches ([ADR-0007](../adr/0007-hybrid-retrieval-and-cited-answers.md), [ADR-0013](../adr/0013-api-contract-indexing-and-query-routing.md)).
- `PersistenceFoundationTests.OnlyPerProfilePartialHnswIndexes_ExistInDatabase` enforces that `ix_retrieval_chunks_api_specs_hnsw`, `ix_retrieval_chunks_code_hnsw`, and `ix_retrieval_chunks_docs_hnsw` are the exact three `hnsw`/`ivfflat` indexes in the database.

---

## 5. Migration vs. EF Core Configuration Alignment Notes

Verified by comparing `0001`–`0025` (`v1.1.2`) against `HemouWriteDbContext.cs` and all 19 `IEntityTypeConfiguration<>` files (6 `Knowledge` + 2 `Conversation` + 3 `Workflow` + 2 `Evaluation` + 5 `SoftwareKnowledge` + 1 `Identity`; enforced at runtime by `PersistenceFoundationTests.EfCoreModel_AlignsWithDbUpSchemaInInformationSchema`):

1. **All 19 EF-mapped tables (6 `knowledge` + 2 `conversation` + 3 `workflow` + 2 `evaluation` + 5 `software_knowledge` + 1 `identity`) have 100% column-name alignment** between DbUp migrations and EF Core configurations (`StoredBlobEntityConfiguration`, `DocumentEntityConfiguration` incl. `0008` `acl_overridden*` & `0013` `parent_document_id` self-FK, `IngestionJobEntityConfiguration` incl. `0007` `created_by` & `target_document_id` & `0013` `retry_count`, `RevisionGroupEntityConfiguration`, `ExtractedFieldEntityConfiguration`, `ReviewItemEntityConfiguration`, `ConversationEntityConfiguration`, `MessageEntityConfiguration`, `WorkflowRunEntityConfiguration`, `WorkflowStepEntityConfiguration`, `ApprovalRequestEntityConfiguration` incl. `ActionDiff` `ComplexProperty`, `dispatch_attempted_at`, and `status_updated_at` (`0022`/`0023`), `EvalRunConfiguration`, `EvalResultConfiguration`, `CodeRepositoryConfiguration` incl. `acl_version`, `CodeUnitConfiguration`, `CodeSymbolConfiguration`, `ApiContractConfiguration` incl. `acl_version`, `ApiOperationConfiguration`, `DataSubjectRequestEntityConfiguration`).
2. **Intentional EF Core FK omissions (ADR-0003 — DbUp owns DDL):**
   - `DocumentEntityConfiguration` does not declare `.HasOne<StoredBlob>()` for `blob_hash` → `knowledge.blobs(hash)` (enforced in SQL by `0001`), while it *does* declare `.HasOne<RevisionGroup>()` (`revision_group_id`) and `.HasOne<Document>()` (`parent_document_id`, `0013`, both `DeleteBehavior.SetNull`).
   - `RevisionGroupEntityConfiguration` does not declare `.HasOne<Document>()` for `current_document_id` → `knowledge.documents(id)` (enforced in SQL by `0003` as `DEFERRABLE INITIALLY DEFERRED`; omitting it in EF Core avoids circular save-ordering graphs).
   - `IngestionJobEntityConfiguration` maps `target_document_id` without a FK (matching SQL `0007`, which intentionally omits a FK so historical `SingleDocument` job records survive document deletion).
   - `ApprovalRequestEntityConfiguration` maps `workflow_run_id` without `.HasOne<WorkflowRun>()` (enforced in SQL by `0009` with `ON DELETE CASCADE`; `WorkflowRun` and `ApprovalRequest` are separate aggregate roots).
   - `CodeUnitConfiguration`, `CodeSymbolConfiguration`, and `ApiContractConfiguration` map `repository_id` without `.HasOne<CodeRepositoryEntity>()` (all enforced in SQL by `0014`/`0016` with `ON DELETE CASCADE`; `CodeUnitConfiguration` configures `.HasMany(x => x.Symbols).WithOne(s => s.CodeUnit).HasForeignKey(s => s.CodeUnitId).OnDelete(DeleteBehavior.Cascade)` and `ApiContractConfiguration` configures `.HasMany(x => x.Operations).WithOne(o => o.ApiContract).HasForeignKey(o => o.ApiContractId).OnDelete(DeleteBehavior.Cascade)`).
   - Unique constraints (except `HasIndex(...).IsUnique()` on `CodeRepositoryConfiguration`, `CodeUnitConfiguration`, `ApiContractConfiguration`, and `ApiOperationConfiguration`), `CHECK` constraints, `EXCLUDE` constraints, triggers, default SQL expressions, and indexes are owned exclusively by DbUp SQL scripts, not EF Core fluent API. Note that `ApiContractConfiguration` uses `.HasIndex(x => new { x.RepositoryId, x.RelativePath }).IsUnique()` while SQL `0016` uses PostgreSQL 15+ `UNIQUE NULLS NOT DISTINCT (repository_id, relative_path)` so standalone (`repository_id IS NULL`) contract paths are also deduplicated.
3. **Intentional EF Core non-mapping of 24 tables (`retrieval.*`, `audit.*`, `hemou_meta.*`, `software_knowledge.{code_snapshots, service_nodes, node_assertions, graph_edges, graph_slices}`, `conversation.{message_citations, message_feedback}`):**
   - `retrieval.chunks`, `retrieval.document_metadata`, `retrieval.code_repository_acls`, and `retrieval.api_contract_acls` are excluded from `HemouWriteDbContext` by design (Decision X1 / ADR-0003 / ADR-0012 / ADR-0013) and accessed via `PostgresRetrievalProjectionWriter`, `PostgresCodeProjectionWriter`, `CodeKnowledgeOutboxConsumer`, `ApiContractsOutboxConsumer`, and retrieval read stores.
   - `software_knowledge.code_snapshots` (`DapperCodeSnapshotCatalog` / `DapperCodeSnapshotReadStore`) and the 4 service-graph tables `software_knowledge.{service_nodes, node_assertions, graph_edges, graph_slices}` (`DapperServiceGraphRepository` / `PostgresServiceGraphReadService` / `DapperGraphSourceProvider`, [ADR-0014](../adr/0014-postgres-service-graph-and-graphrag.md)) are intentionally unmapped in EF Core so per-repository set-based slice replacement (`unnest` batch upserts under advisory lock) and bounded recursive CTE traversals run directly via Dapper on `IDbSession` / `IDbConnectionFactory`.
   - `conversation.message_citations` and `conversation.message_feedback` are intentionally unmapped in EF Core (`MessageEntityConfiguration` calls `builder.Ignore(x => x.Citations)`); `EfConversationRepository` persists citations and feedback via raw `NpgsqlCommand` on `IDbSession`.
   - `audit.audit_entries`, `audit.audit_payloads`, `hemou_meta.outbox_messages`, `hemou_meta.outbox_consumer_dedupe`, `hemou_meta.schemaversions`, `hemou_meta.retrieval_cache_state`, and all 7 `hemou_meta.admin_*` configuration tables (`0012`, extended in `0021` & `0025`) are intentionally unmapped in EF Core and accessed strictly via Dapper (`OutboxUnitOfWorkDecorator`, `OutboxDispatcherService`, `AuditOutboxConsumer`, `PostgresAuditEntryRepository`, `AuditRetentionWorker`, `AuditReadStore`, `PostgresRetrievalCacheEpochStore`, `AdminConfigurationRepository`, `AdminConfigurationReadStore`, `AdminConfigurationSnapshotProvider`) or DbUp.
4. **Idempotent `IF NOT EXISTS` column clauses in `0003`, backfills/sanitization in `0006`, `0015`, & `0021`, & genesis seed in `0010`:**
   - `0003_document_intelligence_schema.sql` repeats `ADD COLUMN IF NOT EXISTS` for four M2-seam columns already introduced in `0001` (`knowledge.documents.extractor_version`, `knowledge.documents.is_outdated`, `retrieval.chunks.document_type`, `retrieval.chunks.is_current_revision`); these are harmless no-ops on databases bootstrapped from `0001`.
   - `0006_hybrid_retrieval_and_conversations.sql` runs an idempotent backfill (`INSERT INTO retrieval.document_metadata ... SELECT ... FROM knowledge.documents WHERE status <> 'Deleted' AND cardinality(allowed_principals) > 0 ON CONFLICT (document_id) DO NOTHING`) to seed M1–M2 documents into the new metadata projection.
   - `0010_outbox_and_audit.sql` seeds the fixed genesis row (`sequence_number = 0`, `action_type = 'Genesis'`) into `audit.audit_entries` **before** installing the append-only mutation/truncate triggers.
   - `0015_retrieval_source_identity_and_code_profile.sql` backfills `retrieval.chunks.source_entity_id = document_id` for existing `knowledge` rows before dropping `NOT NULL` on `document_id` and adding `chk_retrieval_chunks_knowledge_document_id`. Note that `UNIQUE (document_id, ordinal)` from `0001` remains; PostgreSQL treats multiple `NULL` `document_id` values as distinct for `source_context = 'code'` chunks, which are replaced atomically per `(source_context, source_entity_id)` by `CodeKnowledgeOutboxConsumer`.
   - `0021_external_ai_ingestion_providers.sql` sanitizes pre-existing `hemou_meta.admin_ai_providers.secret_ref` values that fail the `^(env|file):[A-Za-z0-9_.\-/]{1,120}$` regex or contain `..` by setting them to `NULL` before adding `ck_admin_ai_providers_secret_ref_format` (never blindly prefixing legacy values).
5. **Nullable geometry columns with retained `CHECK (... > 0)` (`0005`):** Migration `0005` dropped `NOT NULL` on `knowledge.extracted_fields.page_width_pdf_units`, `page_height_pdf_units`, and `bbox` (supporting fields without PDF bounding boxes, e.g., header/text-only or human-added fields). The `0003` `CHECK (page_width_pdf_units > 0)` and `CHECK (page_height_pdf_units > 0)` constraints remain active and allow `NULL` under PostgreSQL three-valued logic.
6. **Value comparers, `ValueGeneratedNever()`, & column-type nuances:**
   - `ExtractedFieldEntityConfiguration` configures JSONB serialization on `Bbox` without an explicit `ValueComparer<BoundingBox>` (`BoundingBox` is an immutable value record; worth keeping in mind if mutable properties are ever added).
   - `WorkflowRunEntityConfiguration`, `ApprovalRequestEntityConfiguration` (`_involvedDocumentIds` `List<Guid>` → `uuid[]`), and `DataSubjectRequestEntityConfiguration` (`_completedSteps` `List<string>` → `text[]`) map collection backing fields without explicit `ValueComparer`s (benign because `involved_document_ids` is immutable after creation and `completed_steps` updates execute via Dapper `FOR UPDATE` in `PostgresDataSubjectDeletionStepTracker`).
   - `ApprovalRequestEntityConfiguration` (`PayloadHash`), `CodeRepositoryConfiguration` (`AclHash`), `CodeUnitConfiguration` (`FileHash`), and `ApiContractConfiguration` (`FileHash`, `DependencyFingerprint`) omit `.HasColumnType("char(64)")` while SQL declares `char(64) NOT NULL` (benign because SHA-256 hex strings are fixed 64 characters).
   - `EvalRunConfiguration`, `EvalResultConfiguration`, `CodeRepositoryConfiguration`, and `CodeUnitConfiguration` omit `.ValueGeneratedNever()` on `Id` (unlike other configurations including `CodeSymbolConfiguration`, `ApiContractConfiguration`, and `ApiOperationConfiguration`); harmless because application/domain code always assigns non-empty `Guid`s before insert.
7. **Domain-enforced vs. SQL-enforced value constraints & naming:**
   - `knowledge.blobs.hash` (`0001`), `software_knowledge.{code_repositories.acl_hash, code_snapshots.blob_hash, code_units.file_hash}` (`0014`), and `software_knowledge.api_contracts.{file_hash, dependency_fingerprint}` (`0016`) enforce `CHECK (... ~ '^[0-9a-f]{64}$')` in SQL, whereas `knowledge.documents.content_hash`, `workflow.approval_requests.payload_hash`, and `audit.audit_entries.{payload_digest, prev_hash, entry_hash}` (`char(64)`) rely on domain/application hashing (`ContentHash`, `PayloadHasher`, `ChainHash`) rather than SQL regex `CHECK`s.
   - `retrieval.code_repository_acls.allowed_principals` (`0015`) and `retrieval.api_contract_acls.allowed_principals` (`0017`) omit `CHECK (cardinality(allowed_principals) > 0)` (on `api_contract_acls`, intentionally so removal tombstones can store `'{}'` alongside `is_deleted = true`).
   - `conversation.messages.role` is `text NOT NULL` with no SQL `CHECK` constraint (`user`/`assistant` values are enforced in the `Message` domain entity).
   - Optimistic concurrency column names vary by context: `version` (`int`) on `knowledge.*` & `conversation.conversations`, `row_version` (`integer`) on `workflow.*`, and `acl_version` (`bigint`) on `software_knowledge.{code_repositories, api_contracts}`.
   - `hemou_meta.admin_settings.retrieval_cache_enabled` (`0012`) defines SQL `DEFAULT true`, whereas appsettings defaults `RetrievalCacheEnabled = false` for multi-instance safety (ADR-0011; applies only once an admin row is inserted/overridden).
   - `hemou_meta.admin_sources.index_profile` and `hemou_meta.admin_templates.document_type` intentionally carry no SQL FKs to `admin_index_profiles` / `admin_document_types` because baseline profiles and document types may live solely in `appsettings` until overridden in the database.
   - `ConversationEntityConfiguration`, `WorkflowRunEntityConfiguration`, `ApprovalRequestEntityConfiguration`, and `DataSubjectRequestEntityConfiguration` rely on EF Core convention to ignore `AggregateRoot.DomainEvents` (`IReadOnlyCollection<IDomainEvent>`), whereas `Knowledge` and `EvalRunConfiguration` call `builder.Ignore(x => x.DomainEvents)` explicitly (no schema impact).
   - `identity.data_subject_requests` uses `_utc`-suffixed timestamp columns (`requested_at_utc`, `completed_at_utc`), whereas earlier schemas use unsuffixed `timestamptz` names (`created_at`, `updated_at`, `completed_at`).
   - `DbMigrationRunner.RunMigrations()` now runs `DatabasePreflightChecker.EnsureValid()` and `PreMigrationBackupGate.Validate(scripts.Count > 0)` before applying pending scripts (M11 / [ADR-0015](../adr/0015-production-readiness-and-compliance.md)).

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
| **M6 — Audit, Observability & Evaluation** | [M006 Spec](../milestones/M006-audit-observability-evaluation.md) · [M006 Prep Digest](../plans/m006-prep-digest.md) | `0010_outbox_and_audit.sql`<br>`0011_feedback_and_evaluation.sql` | Added `hemou_meta.outbox_messages` (12 cols, `UNIQUE(event_id)`, partial index `ix_outbox_messages_unprocessed`) and `hemou_meta.outbox_consumer_dedupe` (3 cols, composite PK `(consumer_name, event_id)`); created `audit` schema with append-only hash-chained `audit.audit_entries` (12 cols, explicit `sequence_number` PK seeded with genesis row `0`, `UNIQUE(id)`, `UNIQUE(source_event_id)`, `BEFORE UPDATE OR DELETE` & `BEFORE TRUNCATE` triggers via `audit.prevent_audit_entry_mutation()`, 3 btree indexes) and `audit.audit_payloads` (3 cols, FK to `audit_entries(id)`, `ix_audit_payloads_expires_at`) (`0010`); added `conversation.message_feedback` (7 cols, FK CASCADE to `messages(id)`, `UNIQUE(message_id, user_principal)`, `ThumbsUp`/`ThumbsDown` CHECK, `ix_message_feedback_message_id`) and created `evaluation` schema with `evaluation.eval_runs` (10 cols, `mode`/`status` CHECKs, `ix_eval_runs_run_at`) and `evaluation.eval_results` (5 cols, FK CASCADE to `eval_runs(id)`, `UNIQUE(eval_run_id, question_id)`, `ix_eval_results_eval_run_id`) (`0011`). |
| **M7 — More Formats, OCR & Enterprise Hardening (Stream 1)** | [M007 Spec](../milestones/M007-more-formats-hardening.md) · [M007 Prep Digest](../plans/m007-prep-digest.md) | `0012_admin_configuration.sql`<br>`0013_archive_lineage_and_dead_letter.sql` | Added 7 runtime admin configuration override tables in `hemou_meta`: `admin_sources` (7 cols), `admin_formats` (7 cols), `admin_document_types` (5 cols), `admin_templates` (5 cols), `admin_index_profiles` (8 cols), `admin_ai_providers` (9 cols), and singleton `admin_settings` (9 cols, `CHECK (id = 1)`) with 13 `CHECK` constraints (`0012`); extended `knowledge.documents` with self-referencing `parent_document_id` (`REFERENCES knowledge.documents(id) ON DELETE SET NULL`) + btree index `ix_knowledge_documents_parent_document_id`, and extended `knowledge.ingestion_jobs` with `retry_count` (`CHECK >= 0`) and `ck_knowledge_ingestion_jobs_status` (`Queued|Running|Completed|Failed|DeadLettered`) (`0013`). |
| **M8 — Code Knowledge (Track B, Stream 2)** | [M008 Spec](../milestones/M008-code-knowledge-track-b.md) · [M008 Prep Digest](../plans/m008-prep-digest.md) | `0014_software_knowledge_schema.sql`<br>`0015_retrieval_source_identity_and_code_profile.sql` | Enabled `pg_trgm`; created `software_knowledge` schema with `code_repositories` (9 cols, `UNIQUE(name)`, `acl_version` concurrency token, GIN on `allowed_principals`), `code_snapshots` (8 cols, composite PK `(repository_id, commit_sha, relative_path)`, FK NO ACTION to `code_repositories`), `code_units` (10 cols, FK CASCADE to `code_repositories`, `UNIQUE(repository_id, relative_path)`, btree + GIN), and `code_symbols` (10 cols, FKs CASCADE to `code_units` & `code_repositories`, 2 btree + `ix_code_symbols_fqn_trgm` `gin_trgm_ops` + GIN on `allowed_principals`) (`0014`); extended `retrieval.chunks` with `source_context`, `source_entity_id` (backfilled from `document_id`), `code_locator` JSONB, nullable `document_id` with `chk_retrieval_chunks_knowledge_document_id`, btree `ix_retrieval_chunks_source_identity`, and partial expression HNSW index `ix_retrieval_chunks_code_hnsw` (`code` profile `vector(768)` cosine ops); added `retrieval.code_repository_acls` (4 cols, monotonic `acl_version` guard, zero cross-schema FKs) (`0015`). |
| **M9 — API Contracts & Query Router (Track B, Stream 2)** | [M009 Spec](../milestones/M009-api-contracts-query-router.md) · [M009 Prep Digest](../plans/m009-prep-digest.md) | `0016_api_contracts_schema.sql`<br>`0017_retrieval_api_specs_profile.sql` | Added `software_knowledge.api_contracts` (15 cols, nullable FK CASCADE to `code_repositories`, `uq_api_contracts_repository_path UNIQUE NULLS NOT DISTINCT (repository_id, relative_path)`, `acl_version` concurrency token, 8 `CHECK`s, btree + GIN) and `software_knowledge.api_operations` (11 cols, FK CASCADE to `api_contracts`, `uq_api_operations_contract_identifier UNIQUE (api_contract_id, identifier)`, `effective_auth_requirements_json` defaulting to `{"kind":"unknown"}`, 3 `CHECK`s, btree + GIN) (`0016`); extended `retrieval.chunks` with `api_locator` JSONB and partial expression HNSW index `ix_retrieval_chunks_api_specs_hnsw` (`api_specs` profile `vector(768)` cosine ops); added `retrieval.api_contract_acls` (5 cols, monotonic `acl_version` + durable `is_deleted` tombstone guard, zero cross-schema FKs) (`0017`). |
| **M10 — Service Dependency Graph & GraphRAG (Track B, Stream 2)** | [M010 Spec](../milestones/M010-service-graph-graphrag.md) · [M010 Prep Digest](../plans/m010-prep-digest.md) | `0018_service_graph_schema.sql`<br>`0019_service_graph_traversal_and_slices.sql` | Added `software_knowledge.service_nodes` (4 cols, canonical identity only, `uq_service_nodes_canonical_key`), `software_knowledge.node_assertions` (15 cols, FKs CASCADE to `service_nodes` & `code_repositories`, `uq_node_assertions_node_repository`, `ck_node_assertions_line_range`, GIN on `allowed_principals`), and `software_knowledge.graph_edges` (15 cols, FKs CASCADE to `service_nodes` [from/to] & `code_repositories`, `ck_graph_edges_no_self_loop`, `ck_graph_edges_line_range`, `uq_graph_edges_identity`, GIN on `allowed_principals`) (`0018`); added 6 traversal/lookup btree indexes (`ix_graph_edges_from_node_id`, `ix_graph_edges_to_node_id`, `ix_graph_edges_repository_id`, `ix_node_assertions_repository_id`, `ix_service_nodes_canonical_key_lower`, `ix_node_assertions_display_name_lower`) and `software_knowledge.graph_slices` (7 cols, monotonic `acl_version` + durable `is_deleted` tombstone guard, intentionally no FK to `code_repositories`) (`0019`). All 4 tables are Dapper-managed (`DapperServiceGraphRepository`, `PostgresServiceGraphReadService`). |
| **M11 — Production Readiness (`v1.0.0`)** | [M011 Spec](../milestones/M011-production-readiness.md) · [M011 Prep Digest](../plans/m011-prep-digest.md) | `0020_data_subject_requests.sql` | Created `identity` schema with `identity.data_subject_requests` (10 cols, `request_type` `Export|Delete` & `status` `Pending|InProgress|Completed|Failed` `CHECK`s, `completed_steps` `text[]`, btree `ix_identity_data_subject_requests_subject_id` on `(subject_id, requested_at_utc DESC)`), mapped by `DataSubjectRequestEntityConfiguration`. Coordinates cross-context GDPR erasure via `UserDataDeletionRequestedV1` outbox consumers (incl. `audit.audit_payloads` deletion + `AuditPayloadTombstoned` hash-chain entry without altering `audit.audit_entries`), step-tracked under `SELECT ... FOR UPDATE`, with `DsrRetentionWorker` cleanup and pre-migration backup gate in `DbMigrationRunner`. |
| **M12 — External AI Ingestion Providers & Egress Policy (`v1.1.0`)** | [ADR-0016](../adr/0016-external-ai-ingestion-providers-and-egress-policy.md) | `0021_external_ai_ingestion_providers.sql` | Extended `hemou_meta.admin_ai_providers` (+9 cols: `supports_embeddings`, `supports_extraction`, `supports_ocr`, `auth_scheme`, `auth_header_name`, `is_external`, `embedding_dimensions`, `max_requests_per_minute`, `max_tokens_per_day`, legacy `secret_ref` cleanup, and 5 named `CHECK`s incl. `env:`/`file:` `ck_admin_ai_providers_secret_ref_format`), `hemou_meta.admin_sources` (+3 cols: `allow_external_ai_egress`, `data_classification` with `ck_admin_sources_data_classification`, `pii_redaction_before_external`), and `hemou_meta.admin_index_profiles` (+3 nullable stage-provider FKs `embedding_provider_id`, `extraction_provider_id`, `ocr_provider_id` referencing `hemou_meta.admin_ai_providers(id) ON DELETE RESTRICT`). All 3 tables remain Dapper-managed (`AdminConfigurationRepository`, `AdminConfigurationReadStore`, `AdminConfigurationSnapshotProvider`). |
| **O1 A1 — Runtime Role Split & Postgres Backplane (`v1.1.0`)** | PR #3, PR #4 | `0022_workflow_approval_status_updated_at_and_cache_state.sql`<br>`0023_workflow_approval_status_updated_at_backfill.sql`<br>`0024_workflow_recovery_indexes.nontransactional.sql` | Added `workflow.approval_requests.status_updated_at` (`NOT NULL DEFAULT now()`) and singleton `hemou_meta.retrieval_cache_state` (`id = 1`, `epoch`, `updated_at`) for cross-process cache-epoch tracking (`0022`); backfilled `status_updated_at` from `COALESCE(executed_at, decided_at, execution_intent_recorded_at, created_at)` (`0023`); added concurrent non-transactional recovery indexes `workflow.ix_workflow_runs_active_updated_at` (partial btree on active runs) and `workflow.ix_approval_requests_status_updated_at` (btree on `(status_updated_at ASC, id ASC)`) (`0024`). |
| **PR #7 — Admin Field Schema Validator Key Migration (`v1.1.0`)** | PR #7 | `0025_admin_document_types_legacy_validator_key.sql` | Data migration converting legacy built-in validator keys stored in `hemou_meta.admin_document_types.fields[*].validationRegex` to `validatorKey` (`none`, `non_empty`, `drawing_number`, `revision`, `date`, `scale`, `sheet`, `cert_number`). |

### Planned Milestone Sync Tracker (Post-`v1.1.2`)

> This document is maintained in place after each milestone's migrations land. Future post-`v1.1.2` migrations (`0026+`) will be promoted to **Completed Milestones** and reflected in Sections 1–5 upon each milestone sync.

| Milestone | Spec / Plan | Migrations | Status | Expected Schema Areas |
| :--- | :--- | :--- | :---: | :--- |
| **Next Milestone (`0026+`)** | *(pending)* | `0026+` *(pending)* | Pending | Upcoming post-`v1.1.2` schema additions. |

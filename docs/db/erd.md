# Hemou Database Entity Relationship Diagram (ERD)

> **Source of Truth:** DbUp embedded SQL migrations in [`src/Hemou.Infrastructure/Persistence/Migrations/`](../../src/Hemou.Infrastructure/Persistence/Migrations/) (`0001`–`0005`), [`DbMigrationRunner.cs`](../../src/Hemou.Infrastructure/Persistence/DbMigrationRunner.cs), and EF Core entity configurations in `HemouWriteDbContext` (`src/Hemou.Infrastructure/Knowledge/**/*EntityConfiguration.cs`).
>
> **Current Sync State:** Milestones **M1 + M2** (`0001_initial_schema.sql` through `0005_deferrable_current_revision_constraint.sql`) | Verified at commit `56e2c6e`
> **Database Engine:** PostgreSQL + `pgvector` (`vector`) + `btree_gist`
> **Architecture References:** [Domain Model](../domain-model.md) · [Architecture](../architecture.md) · [ADR-0003 (CQRS / DbUp)](../adr/0003-cqrs-efcore-write-dapper-read-dbup.md) · [ADR-0005 (SKIP LOCKED Queue)](../adr/0005-postgres-skip-locked-queue.md) · [ADR-0006 (Document Intelligence & Revision Sync)](../adr/0006-layered-document-intelligence.md)

---

## Inventory Summary (Migrations `0001`–`0005`)

| Category | Count | Details |
| :--- | :---: | :--- |
| **PostgreSQL Extensions** | 2 | `vector` (`0001`), `btree_gist` (`0005`) |
| **Schemas** | 3 | `knowledge` (6 tables), `retrieval` (1 table), `hemou_meta` (1 DbUp journal table) |
| **Tables** | 8 | 7 application/domain tables + 1 DbUp metadata table |
| **Enforced SQL Foreign Keys** | 5 | All intra-`knowledge` schema (0 cross-schema FKs) |
| **Decision X1 Logical Cross-Context References** | 1 | `retrieval.chunks.document_id` → `knowledge.documents.id` (same UoW, no SQL FK) |
| **Primary Keys** | 8 | One per table |
| **Table-Level `UNIQUE` Constraints** | 4 | `(source, external_id)`, `(document_id, ordinal)`, `(identity_key)`, `(document_id, field_name)` |
| **Exclusion (`EXCLUDE`) Constraints** | 1 | `ex_documents_single_current` (`GiST`, `DEFERRABLE INITIALLY DEFERRED`, `0005`) |
| **Column `CHECK` Constraints** | 20 | Across `blobs` (3), `documents` (3), `chunks` (2), `ingestion_jobs` (6), `extracted_fields` (4), `review_items` (2) |
| **Stored Generated Columns** | 1 | `retrieval.chunks.tsv` (`tsvector GENERATED ALWAYS AS (to_tsvector(fts_config, content)) STORED`) |
| **Active Explicit Indexes (`CREATE [UNIQUE] INDEX`)** | 13 | 3 `GIN`, 8 `btree`, 2 partial unique `btree` (1 partial unique index from `0004` dropped in `0005`) |
| **ANN Vector Indexes (`HNSW` / `IVFFlat`)** | 0 | Intentionally deferred to [M3](../milestones/M003-hybrid-search-cited-answers.md) (verified by `NoHnswOrIvfFlatIndex_ExistsAnywhereInDatabase`) |

---

## 1. Cross-Schema Overview Diagram

Solid lines (`--`) denote **enforced PostgreSQL Foreign Keys** (strictly within a single bounded-context schema). Dashed lines (`..`) denote **Decision X1 Logical Cross-Context References** synchronized atomically inside the same `EfCoreUnitOfWork` + `IDbSession` PostgreSQL transaction with **no** cross-schema SQL FK.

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
        text source "partial unique while Queued|Running"
        text kind "NOT NULL"
        text status "NOT NULL"
        uuid lease_token "NULL, fencing token (0002)"
        int version "concurrency token"
    }

    retrieval_chunks {
        uuid id PK
        uuid document_id UK "Decision X1 logical ref -> knowledge.documents.id (NO SQL FK)"
        int ordinal UK "UNIQUE(document_id, ordinal)"
        vector embedding "unfixed dims (atttypmod=-1)"
        tsvector tsv "GENERATED STORED"
        text_array allowed_principals "text[], non-empty"
        text document_type "DEFAULT 'Generic'"
        bool is_current_revision "DEFAULT true"
        text index_profile "NOT NULL"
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

    %% Decision X1 Logical Cross-Context Reference (NO SQL FK)
    knowledge_documents ||..o{ retrieval_chunks : "Decision X1 Logical Ref: document_id (same UoW, NO FK)"
```

> **Note:** `knowledge.ingestion_jobs` and `hemou_meta.schemaversions` are standalone operational/metadata tables with no incoming or outgoing SQL foreign keys.

---

## 2. Per-Schema Detailed ERDs

> **Mermaid Type Notation:** To preserve universal Mermaid `erDiagram` parser compatibility, multi-word or bracketed PostgreSQL types appear as single tokens (`char_64` = `char(64)`, `text_array` = `text[]`, `double_precision` = `double precision`, `varchar_255` = `varchar(255)`). Exact PostgreSQL DDL types appear in the column comments and Section 3 tables.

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
        text source "NOT NULL, partial unique while Queued|Running"
        text kind "NOT NULL (IngestionJobKind)"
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
        int version "NOT NULL, DEFAULT 1 (concurrency token)"
    }

    blobs ||--o{ documents : "blob_hash -> hash (ON DELETE NO ACTION)"
    revision_groups |o--o{ documents : "revision_group_id -> id (ON DELETE SET NULL)"
    documents |o--o| revision_groups : "current_document_id -> id (ON DELETE SET NULL, DEFERRABLE)"
    documents ||--o{ extracted_fields : "document_id -> id (ON DELETE CASCADE)"
    documents ||--o{ review_items : "document_id -> id (ON DELETE CASCADE)"
```

### 2.2 `retrieval` Schema (`Retrieval` Bounded Context)

Owns denormalized search/retrieval projections. Intentionally **unmapped** in `HemouWriteDbContext`; written inside the caller's UoW transaction via `PostgresRetrievalProjectionWriter` (`NpgsqlCommand` on shared `IDbSession`) and read via Dapper (`PostgresRetrievalChunkReader`).

```mermaid
erDiagram
    chunks {
        uuid id PK "NOT NULL"
        uuid document_id UK "NOT NULL, Decision X1 logical ref -> knowledge.documents.id (NO FK), UNIQUE(document_id, ordinal)"
        int ordinal UK "NOT NULL, UNIQUE(document_id, ordinal)"
        text content "NOT NULL"
        jsonb locator "NOT NULL (page/line/section/char/bbox)"
        vector embedding "NULL, unfixed pgvector (atttypmod=-1)"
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
```

### 2.3 `hemou_meta` Schema (Infrastructure / DbUp Migration Journal)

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
| **`knowledge.documents`** | Knowledge | `Document` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `blob_hash` → `knowledge.blobs(hash)` (`NO ACTION`)<br>**SQL FK:** `revision_group_id` → `knowledge.revision_groups(id)` (`ON DELETE SET NULL`) | `UNIQUE (source, external_id)`<br>`CHECK (size_bytes >= 0)`<br>`CHECK (cardinality(allowed_principals) > 0)`<br>`CHECK (classification_confidence IS NULL OR (classification_confidence >= 0.0 AND classification_confidence <= 1.0))`<br>**`EXCLUDE` (`0005`):** `ex_documents_single_current` `EXCLUDE USING gist (revision_group_id WITH =) WHERE (is_current_revision AND revision_group_id IS NOT NULL) DEFERRABLE INITIALLY DEFERRED` | `ix_knowledge_documents_metadata_gin` (`GIN (metadata)`, `0001`)<br>`ix_knowledge_documents_revision_group_id` (`btree (revision_group_id)`, `0003`)<br>`ix_knowledge_documents_type_current` (`btree (document_type, is_current_revision)`, `0003`)<br>*(GiST index backs `ex_documents_single_current`; `ux_knowledge_documents_current_revision` from `0004` was dropped in `0005`)* | `0001`, `0003`, `0004`, `0005` |
| **`knowledge.revision_groups`** | Knowledge | `RevisionGroup` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `current_document_id` → `knowledge.documents(id)` (`ON DELETE SET NULL DEFERRABLE INITIALLY DEFERRED`) | `UNIQUE (identity_key)` | *(PK + `UNIQUE (identity_key)`)* | `0003` |
| **`knowledge.extracted_fields`** | Knowledge | `ExtractedField` (Child Entity of `Document`) | `id` (`uuid`) | **SQL FK:** `document_id` → `knowledge.documents(id)` (`ON DELETE CASCADE`) | `UNIQUE (document_id, field_name)`<br>`CHECK (confidence >= 0.0 AND confidence <= 1.0)`<br>`CHECK (page >= 1)`<br>`CHECK (page_width_pdf_units > 0)` *(nullable since `0005`)*<br>`CHECK (page_height_pdf_units > 0)` *(nullable since `0005`)* | `ix_knowledge_extracted_fields_document_id` (`btree (document_id)`, `0003`) | `0003`, `0005` |
| **`knowledge.review_items`** | Knowledge | `ReviewItem` (Aggregate Root) | `id` (`uuid`) | **SQL FK:** `document_id` → `knowledge.documents(id)` (`ON DELETE CASCADE`) | `CHECK (status IN ('Pending', 'Accepted', 'Corrected', 'Rejected'))`<br>`CHECK (decision IS NULL OR decision IN ('Accept', 'Correct', 'Reject'))` | `ix_knowledge_review_items_status_created_at` (`btree (status, created_at)`, `0003`)<br>`ix_knowledge_review_items_document_id` (`btree (document_id)`, `0003`)<br>`ux_knowledge_review_items_pending_dedup` (partial unique `btree (document_id, COALESCE(field_name, ''), reason) WHERE status = 'Pending'`, `0004`) | `0003`, `0004` |
| **`knowledge.ingestion_jobs`** | Knowledge | `IngestionJob` (Aggregate Root) | `id` (`uuid`) | *(none)* | `CHECK (discovered >= 0)`<br>`CHECK (processed >= 0)`<br>`CHECK (skipped >= 0)`<br>`CHECK (failed >= 0)`<br>`CHECK (deleted >= 0)`<br>`CHECK (embedding_calls >= 0)` | `ux_knowledge_ingestion_jobs_active_source` (partial unique `btree (source) WHERE status IN ('Queued', 'Running')`, `0001`)<br>`ix_knowledge_ingestion_jobs_status_requested_at` (`btree (status, requested_at)`, `0001`) | `0001`, `0002` |
| **`retrieval.chunks`** | Retrieval | `ChunkProjection` (Read/Search Projection) | `id` (`uuid`) | **Decision X1 Logical Ref (NO SQL FK):** `document_id` → `knowledge.documents(id)` | `UNIQUE (document_id, ordinal)`<br>`CHECK (cardinality(allowed_principals) > 0)`<br>`CHECK (token_count >= 0)`<br>**Generated Column:** `tsv tsvector GENERATED ALWAYS AS (to_tsvector(fts_config, content)) STORED` | `ix_retrieval_chunks_document_id` (`btree (document_id)`, `0001`)<br>`ix_retrieval_chunks_tsv_gin` (`GIN (tsv)`, `0001`)<br>`ix_retrieval_chunks_allowed_principals_gin` (`GIN (allowed_principals)`, `0001`)<br>`ix_retrieval_chunks_document_type_current` (`btree (document_type, is_current_revision)`, `0003`) | `0001`, `0003` |
| **`hemou_meta.schemaversions`** | Infrastructure (DbUp) | DbUp PostgreSQL Journal | `schemaversionsid` (`serial`) | *(none)* | `NOT NULL` on `scriptname`, `applied` | *(PK only)* | `DbMigrationRunner.cs` |

### 3.2 Relationship Matrix (Enforced SQL FKs vs. Decision X1 Logical References)

| Child Table.Column | Parent Table.Column | Enforcement | Delete Rule / Deferrability | Migration |
| :--- | :--- | :--- | :--- | :---: |
| `knowledge.documents.blob_hash` | `knowledge.blobs.hash` | Enforced SQL FK | `ON DELETE NO ACTION` | `0001` |
| `knowledge.documents.revision_group_id` | `knowledge.revision_groups.id` | Enforced SQL FK | `ON DELETE SET NULL` | `0003` |
| `knowledge.revision_groups.current_document_id` | `knowledge.documents.id` | Enforced SQL FK | `ON DELETE SET NULL DEFERRABLE INITIALLY DEFERRED` | `0003` |
| `knowledge.extracted_fields.document_id` | `knowledge.documents.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0003` |
| `knowledge.review_items.document_id` | `knowledge.documents.id` | Enforced SQL FK | `ON DELETE CASCADE` | `0003` |
| `retrieval.chunks.document_id` | `knowledge.documents.id` | **Decision X1 Logical Ref (NO SQL FK)** | Explicit `DELETE FROM retrieval.chunks WHERE document_id = @document_id` inside same UoW (`PostgresRetrievalProjectionWriter`) | `0001` |

---

## 4. Bounded-Context Isolation, Concurrency Locks & Deferred Indexing

### 4.1 Bounded-Context Isolation & Decision X1 Same-UoW Synchronization
- **Zero Cross-Schema Foreign Keys:** `retrieval.chunks.document_id` intentionally has no SQL foreign key to `knowledge.documents(id)` (Decision A-12 / Decision X1). This enforces bounded-context decoupling so `Knowledge` and `Retrieval` schemas remain independently evolvable and enforceable by `Hemou.Architecture.Tests`.
- **Single-Transaction Atomicity (`EfCoreUnitOfWork` + `IDbSession`):** Knowledge writes (EF Core `HemouWriteDbContext`) and Retrieval projection updates (`IRetrievalProjectionWriter` → `PostgresRetrievalProjectionWriter` using raw `NpgsqlCommand`) execute on the same `NpgsqlConnection` and `NpgsqlTransaction`. Any failure rolls back both schemas atomically.
- **Denormalized Filter Columns on `retrieval.chunks`:** `allowed_principals` (`text[]`, non-empty deny-by-default), `document_type` (`DEFAULT 'Generic'`), and `is_current_revision` (`DEFAULT true`) are mirrored on `retrieval.chunks` so Retrieval queries can pre-filter ACLs, document types, and current revisions in SQL without joining `knowledge.documents`.
- **Replace-by-Delete Semantics:** `PostgresRetrievalProjectionWriter.ReplaceDocumentChunksAsync` performs `DELETE FROM retrieval.chunks WHERE document_id = @document_id` followed by inserting the full new chunk set (A-30), and `UpdateRevisionStatusAsync` flips `is_current_revision` / `document_type` atomically across revision-group siblings.

### 4.2 Concurrency Locks, Fencing Tokens & Deferrable Constraints
- **Revision Identity Advisory Locks (`EfRevisionGroupRepository`):** To prevent `40P01` deadlocks when concurrent ingestion or review-decision transactions touch sibling revisions (or move a document between revision groups), `AcquireIdentityLockAsync` acquires transaction-scoped PostgreSQL advisory locks:
  ```sql
  SELECT pg_advisory_xact_lock(hashtextextended(@identityKey, 0));
  ```
  Keys (old and candidate identity keys) are acquired in **sorted ordinal order** before any `knowledge.documents` or `retrieval.chunks` write, and held until UoW commit/rollback ([ADR-0006](../adr/0006-layered-document-intelligence.md)).
- **Deferrable Exclusion Constraint (`0005`):** Migration `0004` initially enforced at-most-one current revision per group via a non-deferrable partial unique index (`ux_knowledge_documents_current_revision`), which could fail mid-transaction when EF Core issued `UPDATE` statements in an order that temporarily marked two siblings `is_current_revision = true` before demoting the old revision. Migration `0005` enables `btree_gist`, drops `ux_knowledge_documents_current_revision`, and replaces it with `ex_documents_single_current` (`EXCLUDE USING gist (revision_group_id WITH =) WHERE (is_current_revision AND revision_group_id IS NOT NULL) DEFERRABLE INITIALLY DEFERRED`), verified at `COMMIT`. Likewise, `knowledge.revision_groups.current_document_id` uses `DEFERRABLE INITIALLY DEFERRED` to break the circular FK cycle with `knowledge.documents.revision_group_id`.
- **Durable Queue Claiming & `lease_token` Fencing (`EfIngestionJobRepository`):** Workers claim queued jobs (or reclaim stale `Running` jobs whose `heartbeat_at < @staleCutoff`) using `SELECT ... FROM knowledge.ingestion_jobs ... ORDER BY requested_at FOR UPDATE SKIP LOCKED LIMIT 1` ([ADR-0005](../adr/0005-postgres-skip-locked-queue.md)). Claiming stamps a fresh `lease_token` (`uuid`, added in `0002`). Every subsequent lease renewal, transaction verification, progress counter increment, completion, and failure `UPDATE` fences on `WHERE id = @jobId AND lease_token = @leaseToken AND status = 'Running'` to prevent split-brain writes from stale workers. Partial unique index `ux_knowledge_ingestion_jobs_active_source` guarantees at most one `Queued` or `Running` job per `source`.
- **Blob Garbage Collection Locking (`BlobGarbageCollector`):** Orphans are swept in batches using `SELECT ... FROM knowledge.blobs WHERE reference_count = 0 ORDER BY updated_at LIMIT @batchSize FOR UPDATE SKIP LOCKED` before deleting rows and removing bytes from object/file storage post-commit.
- **Optimistic Concurrency Tokens:** All 5 mutable `knowledge` aggregate/entity tables (`documents`, `revision_groups`, `extracted_fields`, `review_items`, `ingestion_jobs`) carry `version int NOT NULL DEFAULT 1` mapped as `.IsConcurrencyToken()` in EF Core (`knowledge.blobs` relies on row locks / `FOR UPDATE SKIP LOCKED` and has no `version` column).

### 4.3 Why HNSW Vector Indexing Is Intentionally Deferred to M3
- `retrieval.chunks.embedding` is declared as **unfixed-dimension `vector`** (`atttypmod = -1`, verified by `ChunksEmbeddingColumn_HasNoFixedDimension_AndAcceptsDifferentVectorLengths`) so multiple index profiles (`docs`, later `code` in M8 and `api_specs` in M9) with different embedding dimensions can share one table.
- PostgreSQL `pgvector` HNSW indexes require fixed-dimension vector expressions (e.g., partial expression index `USING hnsw ((embedding::vector(1024)) vector_cosine_ops) WHERE index_profile = 'docs'`).
- Creating an HNSW index in M1/M2 would add premature index-maintenance overhead before retrieval tuning, iterative-scan ACL pre-filtering, and exact-kNN fallback benchmarking land in [M3](../milestones/M003-hybrid-search-cited-answers.md). `PersistenceFoundationTests.NoHnswOrIvfFlatIndex_ExistsAnywhereInDatabase` explicitly enforces that zero `hnsw`/`ivfflat` indexes exist in M1–M2.

---

## 5. Migration vs. EF Core Configuration Alignment Notes

Verified by comparing `0001`–`0005` against `HemouWriteDbContext.cs` and all 6 `*EntityConfiguration.cs` files (and enforced at runtime by `PersistenceFoundationTests.EfCoreModel_AlignsWithDbUpSchemaInInformationSchema`):

1. **All 6 `knowledge` tables have 100% column-name alignment** between DbUp migrations and EF Core configurations (`StoredBlobEntityConfiguration`, `DocumentEntityConfiguration`, `IngestionJobEntityConfiguration`, `RevisionGroupEntityConfiguration`, `ExtractedFieldEntityConfiguration`, `ReviewItemEntityConfiguration`).
2. **Intentional EF Core FK omissions (ADR-0003 — DbUp owns DDL):**
   - `DocumentEntityConfiguration` does not declare `.HasOne<StoredBlob>()` for `blob_hash` → `knowledge.blobs(hash)` (enforced in SQL by `0001`).
   - `RevisionGroupEntityConfiguration` does not declare `.HasOne<Document>()` for `current_document_id` → `knowledge.documents(id)` (enforced in SQL by `0003` as `DEFERRABLE INITIALLY DEFERRED`; omitting it in EF Core avoids circular save-ordering graphs).
   - Unique constraints, `CHECK` constraints, `EXCLUDE` constraints, default SQL expressions, and indexes are owned exclusively by DbUp SQL scripts, not EF Core fluent API.
3. **Intentional EF Core non-mapping of `retrieval.chunks`:** `retrieval.chunks` is excluded from `HemouWriteDbContext` by design (Decision X1 / ADR-0003) and accessed only through `PostgresRetrievalProjectionWriter` and `PostgresRetrievalChunkReader`.
4. **Idempotent `IF NOT EXISTS` column clauses in `0003`:** `0003_document_intelligence_schema.sql` repeats `ADD COLUMN IF NOT EXISTS` for four M2-seam columns already introduced in `0001` (`knowledge.documents.extractor_version`, `knowledge.documents.is_outdated`, `retrieval.chunks.document_type`, `retrieval.chunks.is_current_revision`); these are harmless no-ops on databases bootstrapped from `0001`.
5. **Nullable geometry columns with retained `CHECK (... > 0)` (`0005`):** Migration `0005` dropped `NOT NULL` on `knowledge.extracted_fields.page_width_pdf_units`, `page_height_pdf_units`, and `bbox` (supporting fields without PDF bounding boxes, e.g., header/text-only or human-added fields). The `0003` `CHECK (page_width_pdf_units > 0)` and `CHECK (page_height_pdf_units > 0)` constraints remain active and allow `NULL` under PostgreSQL three-valued logic.
6. **`ExtractedField.Bbox` value conversion:** `ExtractedFieldEntityConfiguration` configures JSONB serialization on `Bbox` without an explicit `ValueComparer<BoundingBox>` (`BoundingBox` is an immutable value record; worth keeping in mind if mutable properties are ever added).
7. **`content_hash` vs. `blobs.hash` regex check:** `knowledge.blobs.hash` enforces `CHECK (hash ~ '^[0-9a-f]{64}$')` in SQL (`0001`), whereas `knowledge.documents.content_hash` (`char(64)`) relies on the `ContentHash` domain value object rather than a SQL regex `CHECK`.

---

## 6. Milestone Schema Evolution Log

Cross-links follow Directive A-15 3-digit naming (`docs/milestones/M001-*.md`..`M011-*.md`, `docs/plans/m002-prep-digest.md`..`m011-prep-digest.md`).

### Completed Milestones

| Milestone | Spec / Plan | Migrations | Schema Changes Summary |
| :--- | :--- | :--- | :--- |
| **M1 — Ingestion Core & Open File Model** | [M001 Spec](../milestones/M001-ingestion-core-open-file-model.md) | `0001_initial_schema.sql`<br>`0002_job_lease_token.sql` | Enabled `vector` extension; created `knowledge`, `retrieval`, and `hemou_meta` (DbUp) schemas; added `knowledge.blobs`, `knowledge.documents`, `knowledge.ingestion_jobs`, and `retrieval.chunks` (unfixed `vector`, stored generated `tsv`, GIN indexes on `metadata`, `tsv`, `allowed_principals`, partial unique active-source job index, M2 seam columns); added `knowledge.ingestion_jobs.lease_token` fencing column (`0002`). |
| **M2 — Document Intelligence** | [M002 Spec](../milestones/M002-document-intelligence.md) · [M002 Prep Digest](../plans/m002-prep-digest.md) | `0003_document_intelligence_schema.sql`<br>`0004_revision_and_review_unique_indexes.sql`<br>`0005_deferrable_current_revision_constraint.sql` | Added `knowledge.revision_groups`, `knowledge.extracted_fields`, and `knowledge.review_items`; extended `knowledge.documents` with classification & revision columns (`classification_confidence`, `classification_method`, `classifier_version`, `revision_group_id`, `revision_label`, `is_current_revision`) and btree indexes on `documents` & `retrieval.chunks` (`0003`); added partial unique pending review dedup index (`ux_knowledge_review_items_pending_dedup`) and temporary current-revision unique index (`0004`); enabled `btree_gist`, replaced non-deferrable current-revision unique index with deferrable GiST exclusion constraint `ex_documents_single_current`, and dropped `NOT NULL` on `extracted_fields` geometry columns (`0005`). |

### Planned Milestone Sync Tracker (M3–M11)

> This document is maintained in place after each milestone's migrations land. Entries below will be promoted to **Completed Milestones** and reflected in Sections 1–5 upon each milestone sync.

| Milestone | Spec / Plan | Migrations | Status | Expected Schema Areas |
| :--- | :--- | :--- | :---: | :--- |
| **M3 — Hybrid Search & Cited Answers** | [M003 Spec](../milestones/M003-hybrid-search-cited-answers.md) · [M003 Prep Digest](../plans/m003-prep-digest.md) | *(pending)* | Pending | Profile-scoped `HNSW` vector index on `retrieval.chunks`, `retrieval` document metadata projection, `conversation` schema tables (conversations, messages, citations). |
| **M4 — Identity & Authorized Tools** | [M004 Spec](../milestones/M004-identity-authorized-tools.md) · [M004 Prep Digest](../plans/m004-prep-digest.md) | *(pending)* | Pending | Identity/principal mapping & tool execution/authorization records (if persisted). |
| **M5 — Workflows & Approvals** | [M005 Spec](../milestones/M005-workflows-approvals.md) · [M005 Prep Digest](../plans/m005-prep-digest.md) | *(pending)* | Pending | `workflow` / approval execution, pending action approvals, and state transitions. |
| **M6 — Audit, Observability & Evaluation** | [M006 Spec](../milestones/M006-audit-observability-evaluation.md) · [M006 Prep Digest](../plans/m006-prep-digest.md) | *(pending)* | Pending | Append-only hash-chained `audit` tables (entries & redactable payloads) and evaluation run tracking. |
| **M7 — More Formats, OCR & Enterprise Hardening** | [M007 Spec](../milestones/M007-more-formats-hardening.md) · [M007 Prep Digest](../plans/m007-prep-digest.md) | *(pending)* | Pending | OCR status/reprocessing support, connector/source administration tables. |
| **M8 — Code Knowledge (Track B)** | [M008 Spec](../milestones/M008-code-knowledge-track-b.md) · [M008 Prep Digest](../plans/m008-prep-digest.md) | *(pending)* | Pending | Git/code indexing metadata & `code` index profile HNSW index. |
| **M9 — API Contracts & Query Router** | [M009 Spec](../milestones/M009-api-contracts-query-router.md) · [M009 Prep Digest](../plans/m009-prep-digest.md) | *(pending)* | Pending | OpenAPI/AsyncAPI contract indexing & `api_specs` index profile HNSW index. |
| **M10 — Service Dependency Graph & GraphRAG** | [M010 Spec](../milestones/M010-service-graph-graphrag.md) · [M010 Prep Digest](../plans/m010-prep-digest.md) | *(pending)* | Pending | Service dependency graph nodes/edges tables for blast-radius & GraphRAG traversal. |
| **M11 — Production Readiness** | [M011 Spec](../milestones/M011-production-readiness.md) · [M011 Prep Digest](../plans/m011-prep-digest.md) | *(pending)* | Pending | GDPR `DataSubjectRequest` tracking and audit payload tombstoning support. |

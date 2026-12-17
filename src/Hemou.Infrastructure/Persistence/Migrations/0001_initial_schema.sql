CREATE EXTENSION IF NOT EXISTS vector;

CREATE SCHEMA IF NOT EXISTS knowledge;
CREATE SCHEMA IF NOT EXISTS retrieval;

CREATE TABLE knowledge.blobs (
    hash char(64) PRIMARY KEY CHECK (hash ~ '^[0-9a-f]{64}$'),
    size_bytes bigint NOT NULL CHECK (size_bytes >= 0),
    mime_type text NOT NULL,
    reference_count int NOT NULL CHECK (reference_count >= 0),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE knowledge.documents (
    id uuid PRIMARY KEY,
    source text NOT NULL,
    external_id text NOT NULL,
    title text NOT NULL,
    file_name text NOT NULL,
    extension text NOT NULL,
    declared_mime_type text NOT NULL,
    detected_mime_type text NOT NULL,
    size_bytes bigint NOT NULL CHECK (size_bytes >= 0),
    blob_hash char(64) NOT NULL REFERENCES knowledge.blobs(hash),
    content_hash char(64) NOT NULL,
    level text NOT NULL,
    status text NOT NULL,
    document_type text NOT NULL DEFAULT 'Generic',
    metadata jsonb NOT NULL DEFAULT '{}'::jsonb,
    parser_name text,
    parser_version text,
    extractor_version text,
    warnings jsonb NOT NULL DEFAULT '[]'::jsonb,
    allowed_principals text[] NOT NULL CHECK (cardinality(allowed_principals) > 0),
    embedding_model text,
    index_profile text,
    is_outdated bool NOT NULL DEFAULT false,
    error_message text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    version int NOT NULL DEFAULT 1,
    UNIQUE (source, external_id)
);

CREATE INDEX ix_knowledge_documents_metadata_gin
    ON knowledge.documents USING gin (metadata);

CREATE TABLE retrieval.chunks (
    id uuid PRIMARY KEY,
    document_id uuid NOT NULL,
    ordinal int NOT NULL,
    content text NOT NULL,
    locator jsonb NOT NULL,
    embedding vector,
    embedding_model text NOT NULL,
    fts_config regconfig NOT NULL DEFAULT 'english',
    tsv tsvector GENERATED ALWAYS AS (to_tsvector(fts_config, content)) STORED,
    allowed_principals text[] NOT NULL CHECK (cardinality(allowed_principals) > 0),
    document_type text NOT NULL DEFAULT 'Generic',
    is_current_revision bool NOT NULL DEFAULT true,
    index_profile text NOT NULL,
    token_count int NOT NULL CHECK (token_count >= 0),
    created_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE (document_id, ordinal)
);

CREATE INDEX ix_retrieval_chunks_document_id
    ON retrieval.chunks (document_id);

CREATE INDEX ix_retrieval_chunks_tsv_gin
    ON retrieval.chunks USING gin (tsv);

CREATE INDEX ix_retrieval_chunks_allowed_principals_gin
    ON retrieval.chunks USING gin (allowed_principals);

CREATE TABLE knowledge.ingestion_jobs (
    id uuid PRIMARY KEY,
    source text NOT NULL,
    kind text NOT NULL,
    status text NOT NULL,
    discovered int NOT NULL DEFAULT 0 CHECK (discovered >= 0),
    processed int NOT NULL DEFAULT 0 CHECK (processed >= 0),
    skipped int NOT NULL DEFAULT 0 CHECK (skipped >= 0),
    failed int NOT NULL DEFAULT 0 CHECK (failed >= 0),
    deleted int NOT NULL DEFAULT 0 CHECK (deleted >= 0),
    embedding_calls int NOT NULL DEFAULT 0 CHECK (embedding_calls >= 0),
    requested_at timestamptz NOT NULL DEFAULT now(),
    started_at timestamptz,
    heartbeat_at timestamptz,
    completed_at timestamptz,
    claimed_by text,
    error_message text,
    version int NOT NULL DEFAULT 1
);

CREATE UNIQUE INDEX ux_knowledge_ingestion_jobs_active_source
    ON knowledge.ingestion_jobs (source)
    WHERE status IN ('Queued', 'Running');

CREATE INDEX ix_knowledge_ingestion_jobs_status_requested_at
    ON knowledge.ingestion_jobs (status, requested_at);

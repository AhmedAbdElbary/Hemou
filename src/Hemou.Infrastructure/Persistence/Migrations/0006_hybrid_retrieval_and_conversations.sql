CREATE INDEX IF NOT EXISTS ix_retrieval_chunks_docs_hnsw
    ON retrieval.chunks USING hnsw ((embedding::vector(1024)) vector_cosine_ops)
    WHERE index_profile = 'docs' AND vector_dims(embedding) = 1024;

CREATE TABLE IF NOT EXISTS retrieval.document_metadata (
    document_id uuid PRIMARY KEY,
    source text NOT NULL,
    title text NOT NULL,
    document_type text NOT NULL DEFAULT 'Generic',
    revision_label text NULL,
    is_current_revision bool NOT NULL DEFAULT true,
    allowed_principals text[] NOT NULL CHECK (cardinality(allowed_principals) > 0),
    metadata jsonb NOT NULL DEFAULT '{}'::jsonb,
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_retrieval_document_metadata_gin
    ON retrieval.document_metadata USING gin (metadata);

CREATE INDEX IF NOT EXISTS ix_retrieval_document_metadata_allowed_principals_gin
    ON retrieval.document_metadata USING gin (allowed_principals);

CREATE INDEX IF NOT EXISTS ix_retrieval_document_metadata_type_current
    ON retrieval.document_metadata (document_type, is_current_revision);

CREATE INDEX IF NOT EXISTS ix_retrieval_document_metadata_source
    ON retrieval.document_metadata (source);

INSERT INTO retrieval.document_metadata
    (document_id, source, title, document_type, revision_label, is_current_revision, allowed_principals, metadata, updated_at)
SELECT
    d.id,
    d.source,
    d.title,
    d.document_type,
    d.revision_label,
    d.is_current_revision,
    d.allowed_principals,
    d.metadata,
    d.updated_at
FROM knowledge.documents d
WHERE d.status <> 'Deleted'
  AND cardinality(d.allowed_principals) > 0
ON CONFLICT (document_id) DO NOTHING;

CREATE SCHEMA IF NOT EXISTS conversation;

CREATE TABLE IF NOT EXISTS conversation.conversations (
    id uuid PRIMARY KEY,
    owner_principal text NOT NULL,
    title text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    version int NOT NULL DEFAULT 1
);

CREATE INDEX IF NOT EXISTS ix_conversation_conversations_owner_updated
    ON conversation.conversations (owner_principal, updated_at DESC);

CREATE TABLE IF NOT EXISTS conversation.messages (
    id uuid PRIMARY KEY,
    conversation_id uuid NOT NULL REFERENCES conversation.conversations(id) ON DELETE CASCADE,
    role text NOT NULL,
    content text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_conversation_messages_conversation_created
    ON conversation.messages (conversation_id, created_at);

CREATE TABLE IF NOT EXISTS conversation.message_citations (
    id uuid PRIMARY KEY,
    message_id uuid NOT NULL REFERENCES conversation.messages(id) ON DELETE CASCADE,
    chunk_id uuid NOT NULL,
    document_id uuid NOT NULL,
    locator jsonb NOT NULL,
    quote_snippet text NOT NULL
);

CREATE INDEX IF NOT EXISTS ix_conversation_message_citations_message_id
    ON conversation.message_citations (message_id);

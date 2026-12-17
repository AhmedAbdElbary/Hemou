ALTER TABLE retrieval.chunks
    ADD COLUMN IF NOT EXISTS source_context text NOT NULL DEFAULT 'knowledge',
    ADD COLUMN IF NOT EXISTS source_entity_id uuid NULL,
    ADD COLUMN IF NOT EXISTS code_locator jsonb NULL;

UPDATE retrieval.chunks
SET source_entity_id = document_id
WHERE source_entity_id IS NULL
  AND document_id IS NOT NULL;

ALTER TABLE retrieval.chunks
    ALTER COLUMN document_id DROP NOT NULL;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conname = 'chk_retrieval_chunks_knowledge_document_id'
          AND conrelid = 'retrieval.chunks'::regclass
    ) THEN
        ALTER TABLE retrieval.chunks
            ADD CONSTRAINT chk_retrieval_chunks_knowledge_document_id
            CHECK (source_context <> 'knowledge' OR document_id IS NOT NULL);
    END IF;
END
$$;

CREATE INDEX IF NOT EXISTS ix_retrieval_chunks_source_identity
    ON retrieval.chunks (source_context, source_entity_id);

CREATE INDEX IF NOT EXISTS ix_retrieval_chunks_code_hnsw
    ON retrieval.chunks USING hnsw ((embedding::vector(768)) vector_cosine_ops)
    WHERE index_profile = 'code' AND vector_dims(embedding) = 768;

-- Latest applied repository ACL per code repository (no cross-schema FK); guards against out-of-order events.
CREATE TABLE IF NOT EXISTS retrieval.code_repository_acls (
    repository_id uuid PRIMARY KEY,
    acl_version bigint NOT NULL CHECK (acl_version >= 1),
    allowed_principals text[] NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now()
);

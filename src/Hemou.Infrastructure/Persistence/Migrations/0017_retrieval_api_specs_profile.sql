ALTER TABLE retrieval.chunks
    ADD COLUMN IF NOT EXISTS api_locator jsonb NULL;

-- api_specs profile shares the code profile embedding model (768 dims); FTS uses the per-row fts_config column ('simple').
CREATE INDEX IF NOT EXISTS ix_retrieval_chunks_api_specs_hnsw
    ON retrieval.chunks USING hnsw ((embedding::vector(768)) vector_cosine_ops)
    WHERE index_profile = 'api_specs' AND vector_dims(embedding) = 768;

-- Latest applied ACL per API contract (no cross-schema FK); guards against out-of-order contract events.
-- Removal keeps the row as a durable tombstone (is_deleted) so a delayed index event cannot resurrect content.
CREATE TABLE IF NOT EXISTS retrieval.api_contract_acls (
    api_contract_id uuid PRIMARY KEY,
    acl_version bigint NOT NULL CHECK (acl_version >= 1),
    allowed_principals text[] NOT NULL,
    is_deleted boolean NOT NULL DEFAULT false,
    updated_at timestamptz NOT NULL DEFAULT now()
);

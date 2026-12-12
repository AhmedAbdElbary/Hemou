ALTER TABLE retrieval.chunks
    ADD COLUMN IF NOT EXISTS api_locator jsonb NULL;

-- api_specs profile shares the code profile embedding model (768 dims); FTS uses the per-row fts_config column ('simple').
CREATE INDEX IF NOT EXISTS ix_retrieval_chunks_api_specs_hnsw
    ON retrieval.chunks USING hnsw ((embedding::vector(768)) vector_cosine_ops)
    WHERE index_profile = 'api_specs' AND vector_dims(embedding) = 768;

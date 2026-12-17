ALTER TABLE knowledge.documents
    ADD COLUMN IF NOT EXISTS parent_document_id uuid NULL REFERENCES knowledge.documents(id) ON DELETE SET NULL;

CREATE INDEX IF NOT EXISTS ix_knowledge_documents_parent_document_id
    ON knowledge.documents (parent_document_id);

ALTER TABLE knowledge.ingestion_jobs
    ADD COLUMN IF NOT EXISTS retry_count int NOT NULL DEFAULT 0 CHECK (retry_count >= 0);

ALTER TABLE knowledge.ingestion_jobs
    DROP CONSTRAINT IF EXISTS ck_knowledge_ingestion_jobs_status;

ALTER TABLE knowledge.ingestion_jobs
    ADD CONSTRAINT ck_knowledge_ingestion_jobs_status
    CHECK (status IN ('Queued', 'Running', 'Completed', 'Failed', 'DeadLettered'));

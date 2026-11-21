ALTER TABLE knowledge.ingestion_jobs
    ADD COLUMN IF NOT EXISTS created_by text NULL,
    ADD COLUMN IF NOT EXISTS target_document_id uuid NULL;

DROP INDEX IF EXISTS knowledge.ux_knowledge_ingestion_jobs_active_source;

CREATE UNIQUE INDEX ux_knowledge_ingestion_jobs_active_source
    ON knowledge.ingestion_jobs (source)
    WHERE status IN ('Queued', 'Running') AND kind <> 'SingleDocument';

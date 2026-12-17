ALTER TABLE knowledge.ingestion_jobs
    ADD COLUMN IF NOT EXISTS lease_token uuid;

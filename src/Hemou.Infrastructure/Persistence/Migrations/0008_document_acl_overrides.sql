ALTER TABLE knowledge.documents
    ADD COLUMN IF NOT EXISTS acl_overridden bool NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS acl_overridden_by text NULL,
    ADD COLUMN IF NOT EXISTS acl_overridden_at timestamptz NULL;

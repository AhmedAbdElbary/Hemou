CREATE TABLE IF NOT EXISTS knowledge.revision_groups (
    id uuid PRIMARY KEY,
    identity_key text NOT NULL UNIQUE,
    document_type text NOT NULL,
    current_document_id uuid NULL REFERENCES knowledge.documents(id) ON DELETE SET NULL DEFERRABLE INITIALLY DEFERRED,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    version int NOT NULL DEFAULT 1
);

ALTER TABLE knowledge.documents
    ADD COLUMN IF NOT EXISTS classification_confidence double precision NULL
        CHECK (classification_confidence IS NULL OR (classification_confidence >= 0.0 AND classification_confidence <= 1.0)),
    ADD COLUMN IF NOT EXISTS classification_method text NULL,
    ADD COLUMN IF NOT EXISTS classifier_version text NULL,
    ADD COLUMN IF NOT EXISTS extractor_version text NULL,
    ADD COLUMN IF NOT EXISTS revision_group_id uuid NULL REFERENCES knowledge.revision_groups(id) ON DELETE SET NULL,
    ADD COLUMN IF NOT EXISTS revision_label text NULL,
    ADD COLUMN IF NOT EXISTS is_current_revision bool NOT NULL DEFAULT true,
    ADD COLUMN IF NOT EXISTS is_outdated bool NOT NULL DEFAULT false;

CREATE INDEX IF NOT EXISTS ix_knowledge_documents_revision_group_id
    ON knowledge.documents (revision_group_id);

CREATE INDEX IF NOT EXISTS ix_knowledge_documents_type_current
    ON knowledge.documents (document_type, is_current_revision);

CREATE TABLE IF NOT EXISTS knowledge.extracted_fields (
    id uuid PRIMARY KEY,
    document_id uuid NOT NULL REFERENCES knowledge.documents(id) ON DELETE CASCADE,
    field_name text NOT NULL,
    value text NOT NULL,
    normalized_value text NULL,
    confidence double precision NOT NULL CHECK (confidence >= 0.0 AND confidence <= 1.0),
    method text NOT NULL,
    page int NOT NULL CHECK (page >= 1),
    page_width_pdf_units double precision NOT NULL CHECK (page_width_pdf_units > 0),
    page_height_pdf_units double precision NOT NULL CHECK (page_height_pdf_units > 0),
    bbox jsonb NOT NULL,
    is_personal_data bool NOT NULL DEFAULT false,
    is_human_corrected bool NOT NULL DEFAULT false,
    corrected_by text NULL,
    corrected_at timestamptz NULL,
    version int NOT NULL DEFAULT 1,
    extractor_version text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE (document_id, field_name)
);

CREATE INDEX IF NOT EXISTS ix_knowledge_extracted_fields_document_id
    ON knowledge.extracted_fields (document_id);

CREATE TABLE IF NOT EXISTS knowledge.review_items (
    id uuid PRIMARY KEY,
    document_id uuid NOT NULL REFERENCES knowledge.documents(id) ON DELETE CASCADE,
    field_name text NULL,
    reason text NOT NULL,
    status text NOT NULL CHECK (status IN ('Pending', 'Accepted', 'Corrected', 'Rejected')),
    reviewer text NULL,
    decision text NULL CHECK (decision IS NULL OR decision IN ('Accept', 'Correct', 'Reject')),
    decision_note text NULL,
    corrected_value text NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    resolved_at timestamptz NULL,
    version int NOT NULL DEFAULT 1
);

CREATE INDEX IF NOT EXISTS ix_knowledge_review_items_status_created_at
    ON knowledge.review_items (status, created_at);

CREATE INDEX IF NOT EXISTS ix_knowledge_review_items_document_id
    ON knowledge.review_items (document_id);

ALTER TABLE retrieval.chunks
    ADD COLUMN IF NOT EXISTS document_type text NOT NULL DEFAULT 'Generic',
    ADD COLUMN IF NOT EXISTS is_current_revision bool NOT NULL DEFAULT true;

CREATE INDEX IF NOT EXISTS ix_retrieval_chunks_document_type_current
    ON retrieval.chunks (document_type, is_current_revision);

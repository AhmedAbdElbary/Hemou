CREATE EXTENSION IF NOT EXISTS btree_gist;

DROP INDEX IF EXISTS knowledge.ux_knowledge_documents_current_revision;

ALTER TABLE knowledge.documents
    DROP CONSTRAINT IF EXISTS ex_documents_single_current,
    ADD CONSTRAINT ex_documents_single_current
        EXCLUDE USING gist (revision_group_id WITH =)
        WHERE (is_current_revision AND revision_group_id IS NOT NULL)
        DEFERRABLE INITIALLY DEFERRED;

ALTER TABLE knowledge.extracted_fields
    ALTER COLUMN page_width_pdf_units DROP NOT NULL,
    ALTER COLUMN page_height_pdf_units DROP NOT NULL,
    ALTER COLUMN bbox DROP NOT NULL;

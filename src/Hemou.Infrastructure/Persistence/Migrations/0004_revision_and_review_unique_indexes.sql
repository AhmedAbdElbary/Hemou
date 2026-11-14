CREATE UNIQUE INDEX IF NOT EXISTS ux_knowledge_documents_current_revision
    ON knowledge.documents (revision_group_id)
    WHERE is_current_revision AND revision_group_id IS NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS ux_knowledge_review_items_pending_dedup
    ON knowledge.review_items (document_id, COALESCE(field_name, ''), reason)
    WHERE status = 'Pending';

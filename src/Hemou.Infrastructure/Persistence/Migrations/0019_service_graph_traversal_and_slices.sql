-- Traversal indexes for the bounded recursive CTEs (downstream follows from->to, upstream follows to->from).
CREATE INDEX IF NOT EXISTS ix_graph_edges_from_node_id
    ON software_knowledge.graph_edges (from_node_id);

CREATE INDEX IF NOT EXISTS ix_graph_edges_to_node_id
    ON software_knowledge.graph_edges (to_node_id);

CREATE INDEX IF NOT EXISTS ix_graph_edges_repository_id
    ON software_knowledge.graph_edges (repository_id);

CREATE INDEX IF NOT EXISTS ix_node_assertions_repository_id
    ON software_knowledge.node_assertions (repository_id);

CREATE INDEX IF NOT EXISTS ix_service_nodes_canonical_key_lower
    ON software_knowledge.service_nodes (lower(canonical_key));

CREATE INDEX IF NOT EXISTS ix_node_assertions_display_name_lower
    ON software_knowledge.node_assertions (lower(display_name));

-- One row per repository graph slice. No FK to code_repositories on purpose: a removal tombstone must
-- survive so a late, older rebuild can never resurrect a removed slice.
CREATE TABLE IF NOT EXISTS software_knowledge.graph_slices (
    repository_id uuid PRIMARY KEY,
    commit_sha text NULL CHECK (commit_sha IS NULL OR commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'),
    acl_version bigint NOT NULL CHECK (acl_version >= 1),
    is_deleted boolean NOT NULL DEFAULT false,
    node_count int NOT NULL DEFAULT 0 CHECK (node_count >= 0),
    edge_count int NOT NULL DEFAULT 0 CHECK (edge_count >= 0),
    updated_at timestamptz NOT NULL DEFAULT now()
);

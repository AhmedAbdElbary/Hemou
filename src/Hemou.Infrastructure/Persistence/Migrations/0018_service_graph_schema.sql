CREATE SCHEMA IF NOT EXISTS software_knowledge;

-- Canonical node identity only. Everything repository-owned (names, provenance, ACL, evidence) lives in
-- node_assertions so a repository re-sync or removal never rewrites facts contributed by another repository.
CREATE TABLE IF NOT EXISTS software_knowledge.service_nodes (
    id uuid PRIMARY KEY,
    canonical_key text NOT NULL CHECK (length(btrim(canonical_key)) > 0),
    node_kind text NOT NULL CHECK (node_kind IN ('Service', 'Endpoint', 'Channel', 'EventMessage', 'Schema', 'DataStore')),
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_service_nodes_canonical_key UNIQUE (canonical_key)
);

CREATE TABLE IF NOT EXISTS software_knowledge.node_assertions (
    id uuid PRIMARY KEY,
    node_id uuid NOT NULL REFERENCES software_knowledge.service_nodes(id) ON DELETE CASCADE,
    repository_id uuid NOT NULL REFERENCES software_knowledge.code_repositories(id) ON DELETE CASCADE,
    commit_sha text NOT NULL CHECK (commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'),
    display_name text NOT NULL CHECK (length(btrim(display_name)) > 0),
    aliases text[] NOT NULL DEFAULT '{}',
    metadata_json jsonb NOT NULL DEFAULT '{}'::jsonb,
    evidence_file_path text NULL CHECK (evidence_file_path IS NULL OR length(btrim(evidence_file_path)) > 0),
    evidence_start_line int NULL CHECK (evidence_start_line IS NULL OR evidence_start_line >= 1),
    evidence_end_line int NULL,
    provenance text NOT NULL CHECK (provenance IN ('declared', 'inferred', 'unresolved')),
    confidence real NOT NULL CHECK (confidence >= 0 AND confidence <= 1),
    allowed_principals text[] NOT NULL CHECK (cardinality(allowed_principals) > 0),
    acl_version bigint NOT NULL CHECK (acl_version >= 1),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_node_assertions_line_range CHECK (
        (evidence_start_line IS NULL AND evidence_end_line IS NULL)
        OR (evidence_file_path IS NOT NULL AND evidence_start_line IS NOT NULL AND evidence_end_line >= evidence_start_line)
    ),
    CONSTRAINT uq_node_assertions_node_repository UNIQUE (node_id, repository_id)
);

CREATE INDEX IF NOT EXISTS ix_node_assertions_allowed_principals_gin
    ON software_knowledge.node_assertions USING gin (allowed_principals);

-- Every edge reads "from depends on to"; impact (upstream) traversal follows edges backwards.
CREATE TABLE IF NOT EXISTS software_knowledge.graph_edges (
    id uuid PRIMARY KEY,
    from_node_id uuid NOT NULL REFERENCES software_knowledge.service_nodes(id) ON DELETE CASCADE,
    to_node_id uuid NOT NULL REFERENCES software_knowledge.service_nodes(id) ON DELETE CASCADE,
    edge_kind text NOT NULL CHECK (edge_kind IN ('Calls', 'Publishes', 'Consumes', 'OwnsEndpoint', 'OwnsSchema', 'UsesPayloadSchema', 'ReadsWrites')),
    protocol text NOT NULL CHECK (protocol IN ('http', 'grpc', 'amqp', 'kafka', 'sql', 'other')),
    repository_id uuid NOT NULL REFERENCES software_knowledge.code_repositories(id) ON DELETE CASCADE,
    commit_sha text NOT NULL CHECK (commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'),
    evidence_file_path text NOT NULL CHECK (length(btrim(evidence_file_path)) > 0),
    evidence_start_line int NOT NULL CHECK (evidence_start_line >= 1),
    evidence_end_line int NOT NULL,
    provenance text NOT NULL CHECK (provenance IN ('declared', 'inferred', 'unresolved')),
    confidence real NOT NULL CHECK (confidence >= 0 AND confidence <= 1),
    allowed_principals text[] NOT NULL CHECK (cardinality(allowed_principals) > 0),
    acl_version bigint NOT NULL CHECK (acl_version >= 1),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_graph_edges_no_self_loop CHECK (from_node_id <> to_node_id),
    CONSTRAINT ck_graph_edges_line_range CHECK (evidence_end_line >= evidence_start_line),
    CONSTRAINT uq_graph_edges_identity UNIQUE (from_node_id, to_node_id, edge_kind, protocol, repository_id)
);

CREATE INDEX IF NOT EXISTS ix_graph_edges_allowed_principals_gin
    ON software_knowledge.graph_edges USING gin (allowed_principals);

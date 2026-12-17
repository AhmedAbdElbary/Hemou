CREATE EXTENSION IF NOT EXISTS pg_trgm;

CREATE SCHEMA IF NOT EXISTS software_knowledge;

CREATE TABLE software_knowledge.code_repositories (
    id uuid PRIMARY KEY,
    name text NOT NULL UNIQUE,
    remote_url text NOT NULL,
    branch text NOT NULL,
    last_synced_commit_sha text NULL CHECK (
        last_synced_commit_sha IS NULL
        OR last_synced_commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'
    ),
    acl_hash char(64) NOT NULL CHECK (acl_hash ~ '^[0-9a-f]{64}$'),
    allowed_principals text[] NOT NULL CHECK (cardinality(allowed_principals) > 0),
    acl_version bigint NOT NULL DEFAULT 1 CHECK (acl_version >= 1),
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX ix_code_repositories_allowed_principals_gin
    ON software_knowledge.code_repositories USING gin (allowed_principals);

CREATE TABLE software_knowledge.code_snapshots (
    repository_id uuid NOT NULL REFERENCES software_knowledge.code_repositories(id),
    commit_sha text NOT NULL CHECK (commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'),
    relative_path text NOT NULL,
    blob_hash char(64) NOT NULL CHECK (blob_hash ~ '^[0-9a-f]{64}$'),
    blob_storage_key text NOT NULL,
    language text NOT NULL DEFAULT 'unknown',
    line_count int NOT NULL DEFAULT 0 CHECK (line_count >= 0),
    created_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (repository_id, commit_sha, relative_path)
);

CREATE TABLE software_knowledge.code_units (
    id uuid PRIMARY KEY,
    repository_id uuid NOT NULL REFERENCES software_knowledge.code_repositories(id) ON DELETE CASCADE,
    relative_path text NOT NULL,
    language text NOT NULL,
    file_hash char(64) NOT NULL CHECK (file_hash ~ '^[0-9a-f]{64}$'),
    commit_sha text NOT NULL CHECK (commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'),
    line_count int NOT NULL CHECK (line_count >= 0),
    has_parse_errors boolean NOT NULL DEFAULT false,
    allowed_principals text[] NOT NULL CHECK (cardinality(allowed_principals) > 0),
    updated_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE (repository_id, relative_path)
);

CREATE INDEX ix_code_units_repository_id
    ON software_knowledge.code_units (repository_id);

CREATE INDEX ix_code_units_allowed_principals_gin
    ON software_knowledge.code_units USING gin (allowed_principals);

CREATE TABLE software_knowledge.code_symbols (
    id uuid PRIMARY KEY,
    code_unit_id uuid NOT NULL REFERENCES software_knowledge.code_units(id) ON DELETE CASCADE,
    repository_id uuid NOT NULL REFERENCES software_knowledge.code_repositories(id) ON DELETE CASCADE,
    kind text NOT NULL,
    fully_qualified_name text NOT NULL,
    signature text NOT NULL,
    doc_comment text NULL,
    start_line int NOT NULL CHECK (start_line >= 1),
    end_line int NOT NULL CHECK (end_line >= start_line),
    allowed_principals text[] NOT NULL CHECK (cardinality(allowed_principals) > 0)
);

CREATE INDEX ix_code_symbols_code_unit_id
    ON software_knowledge.code_symbols (code_unit_id);

CREATE INDEX ix_code_symbols_repository_id
    ON software_knowledge.code_symbols (repository_id);

CREATE INDEX ix_code_symbols_fqn_trgm
    ON software_knowledge.code_symbols USING gin (fully_qualified_name gin_trgm_ops);

CREATE INDEX ix_code_symbols_allowed_principals_gin
    ON software_knowledge.code_symbols USING gin (allowed_principals);

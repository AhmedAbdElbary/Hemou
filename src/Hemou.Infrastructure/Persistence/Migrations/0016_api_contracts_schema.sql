CREATE SCHEMA IF NOT EXISTS software_knowledge;

CREATE TABLE IF NOT EXISTS software_knowledge.api_contracts (
    id uuid PRIMARY KEY,
    repository_id uuid NULL REFERENCES software_knowledge.code_repositories(id) ON DELETE CASCADE,
    source_name text NOT NULL CHECK (length(btrim(source_name)) > 0),
    relative_path text NOT NULL CHECK (length(btrim(relative_path)) > 0),
    contract_kind text NOT NULL CHECK (contract_kind IN ('OpenApi', 'AsyncApi', 'Protobuf')),
    spec_version text NOT NULL,
    title text NULL,
    version text NULL,
    commit_sha text NULL CHECK (
        commit_sha IS NULL
        OR commit_sha ~ '^[0-9a-f]{40}([0-9a-f]{24})?$'
    ),
    file_hash char(64) NOT NULL CHECK (file_hash ~ '^[0-9a-f]{64}$'),
    dependency_fingerprint char(64) NOT NULL CHECK (dependency_fingerprint ~ '^[0-9a-f]{64}$'),
    security_schemes_json jsonb NOT NULL DEFAULT '[]'::jsonb,
    allowed_principals text[] NOT NULL CHECK (cardinality(allowed_principals) > 0),
    acl_version bigint NOT NULL DEFAULT 1 CHECK (acl_version >= 1),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_api_contracts_repository_path UNIQUE NULLS NOT DISTINCT (repository_id, relative_path)
);

CREATE INDEX IF NOT EXISTS ix_api_contracts_repository_id
    ON software_knowledge.api_contracts (repository_id);

CREATE INDEX IF NOT EXISTS ix_api_contracts_allowed_principals_gin
    ON software_knowledge.api_contracts USING gin (allowed_principals);

CREATE TABLE IF NOT EXISTS software_knowledge.api_operations (
    id uuid PRIMARY KEY,
    api_contract_id uuid NOT NULL REFERENCES software_knowledge.api_contracts(id) ON DELETE CASCADE,
    operation_kind text NOT NULL CHECK (operation_kind IN ('HttpEndpoint', 'AsyncChannel', 'RpcMethod', 'MessageSchema')),
    identifier text NOT NULL CHECK (length(btrim(identifier)) > 0),
    method_or_direction text NULL,
    path_or_topic text NULL,
    summary text NULL,
    request_schema_json jsonb NULL,
    response_schema_json jsonb NULL,
    effective_auth_requirements_json jsonb NOT NULL DEFAULT '{"kind":"unknown"}'::jsonb,
    allowed_principals text[] NOT NULL CHECK (cardinality(allowed_principals) > 0),
    CONSTRAINT uq_api_operations_contract_identifier UNIQUE (api_contract_id, identifier)
);

CREATE INDEX IF NOT EXISTS ix_api_operations_kind
    ON software_knowledge.api_operations (operation_kind);

CREATE INDEX IF NOT EXISTS ix_api_operations_allowed_principals_gin
    ON software_knowledge.api_operations USING gin (allowed_principals);

CREATE TABLE IF NOT EXISTS hemou_meta.admin_sources (
    name text PRIMARY KEY,
    kind text NOT NULL,
    root_path text NOT NULL,
    index_profile text NOT NULL,
    allowed_principals text[] NOT NULL CHECK (cardinality(allowed_principals) > 0),
    enabled bool NOT NULL DEFAULT true,
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS hemou_meta.admin_formats (
    name text PRIMARY KEY,
    extensions text[] NOT NULL CHECK (cardinality(extensions) > 0),
    mime_types text[] NOT NULL CHECK (cardinality(mime_types) > 0),
    enabled bool NOT NULL DEFAULT true,
    max_bytes bigint NULL CHECK (max_bytes IS NULL OR max_bytes > 0),
    parser_name text NULL,
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS hemou_meta.admin_document_types (
    name text PRIMARY KEY,
    description text NOT NULL DEFAULT '',
    classifier_rules jsonb NOT NULL DEFAULT '[]'::jsonb,
    fields jsonb NOT NULL DEFAULT '[]'::jsonb,
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS hemou_meta.admin_templates (
    id text PRIMARY KEY,
    document_type text NOT NULL,
    signature_rules jsonb NOT NULL DEFAULT '[]'::jsonb,
    zones jsonb NOT NULL DEFAULT '[]'::jsonb,
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS hemou_meta.admin_index_profiles (
    name text PRIMARY KEY,
    embedding_model text NOT NULL,
    embedding_dimensions int NOT NULL CHECK (embedding_dimensions BETWEEN 64 AND 4096),
    full_text_config text NOT NULL,
    target_tokens int NOT NULL CHECK (target_tokens > 0),
    max_tokens int NOT NULL CHECK (max_tokens >= target_tokens),
    overlap_tokens int NOT NULL CHECK (overlap_tokens >= 0 AND overlap_tokens < target_tokens),
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS hemou_meta.admin_ai_providers (
    id text PRIMARY KEY,
    role text NOT NULL,
    provider text NOT NULL,
    endpoint text NOT NULL,
    model text NOT NULL,
    deployment_name text NULL,
    secret_ref text NULL,
    is_active bool NOT NULL DEFAULT true,
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS hemou_meta.admin_settings (
    id int PRIMARY KEY CHECK (id = 1),
    ocr_enabled bool NOT NULL DEFAULT false,
    ocr_languages text[] NOT NULL DEFAULT ARRAY['eng'],
    max_upload_bytes bigint NOT NULL DEFAULT 52428800 CHECK (max_upload_bytes > 0),
    worker_timeout_seconds int NOT NULL DEFAULT 60 CHECK (worker_timeout_seconds > 0),
    worker_memory_mb int NOT NULL DEFAULT 512 CHECK (worker_memory_mb >= 64),
    retrieval_cache_enabled bool NOT NULL DEFAULT true,
    retrieval_cache_ttl_seconds int NOT NULL DEFAULT 60 CHECK (retrieval_cache_ttl_seconds > 0),
    updated_at timestamptz NOT NULL DEFAULT now()
);

ALTER TABLE hemou_meta.admin_ai_providers
    ADD COLUMN IF NOT EXISTS supports_embeddings bool NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS supports_extraction bool NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS supports_ocr bool NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS auth_scheme text NOT NULL DEFAULT 'bearer',
    ADD COLUMN IF NOT EXISTS auth_header_name text NULL,
    ADD COLUMN IF NOT EXISTS is_external bool NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS embedding_dimensions int NULL,
    ADD COLUMN IF NOT EXISTS max_requests_per_minute int NULL,
    ADD COLUMN IF NOT EXISTS max_tokens_per_day bigint NULL;

UPDATE hemou_meta.admin_ai_providers
SET secret_ref = NULL
WHERE secret_ref IS NOT NULL
  AND (
      secret_ref !~ '^(env|file):[A-Za-z0-9_.\-/]{1,120}$'
      OR secret_ref LIKE '%..%'
  );

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_admin_ai_providers_auth_scheme'
          AND conrelid = 'hemou_meta.admin_ai_providers'::regclass
    ) THEN
        ALTER TABLE hemou_meta.admin_ai_providers
            ADD CONSTRAINT ck_admin_ai_providers_auth_scheme
            CHECK (auth_scheme IN ('none', 'bearer', 'api-key', 'custom-header'));
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_admin_ai_providers_embedding_dimensions'
          AND conrelid = 'hemou_meta.admin_ai_providers'::regclass
    ) THEN
        ALTER TABLE hemou_meta.admin_ai_providers
            ADD CONSTRAINT ck_admin_ai_providers_embedding_dimensions
            CHECK (embedding_dimensions IS NULL OR embedding_dimensions BETWEEN 64 AND 4096);
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_admin_ai_providers_max_rpm'
          AND conrelid = 'hemou_meta.admin_ai_providers'::regclass
    ) THEN
        ALTER TABLE hemou_meta.admin_ai_providers
            ADD CONSTRAINT ck_admin_ai_providers_max_rpm
            CHECK (max_requests_per_minute IS NULL OR max_requests_per_minute > 0);
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_admin_ai_providers_max_tpd'
          AND conrelid = 'hemou_meta.admin_ai_providers'::regclass
    ) THEN
        ALTER TABLE hemou_meta.admin_ai_providers
            ADD CONSTRAINT ck_admin_ai_providers_max_tpd
            CHECK (max_tokens_per_day IS NULL OR max_tokens_per_day > 0);
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_admin_ai_providers_secret_ref_format'
          AND conrelid = 'hemou_meta.admin_ai_providers'::regclass
    ) THEN
        ALTER TABLE hemou_meta.admin_ai_providers
            ADD CONSTRAINT ck_admin_ai_providers_secret_ref_format
            CHECK (
                secret_ref IS NULL
                OR (
                    secret_ref ~ '^(env|file):[A-Za-z0-9_.\-/]{1,120}$'
                    AND secret_ref NOT LIKE '%..%'
                )
            );
    END IF;
END $$;

ALTER TABLE hemou_meta.admin_sources
    ADD COLUMN IF NOT EXISTS allow_external_ai_egress bool NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS data_classification text NOT NULL DEFAULT 'Internal',
    ADD COLUMN IF NOT EXISTS pii_redaction_before_external bool NOT NULL DEFAULT true;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_admin_sources_data_classification'
          AND conrelid = 'hemou_meta.admin_sources'::regclass
    ) THEN
        ALTER TABLE hemou_meta.admin_sources
            ADD CONSTRAINT ck_admin_sources_data_classification
            CHECK (data_classification IN ('Public', 'Internal', 'Confidential', 'Restricted'));
    END IF;
END $$;

ALTER TABLE hemou_meta.admin_index_profiles
    ADD COLUMN IF NOT EXISTS embedding_provider_id text NULL REFERENCES hemou_meta.admin_ai_providers(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS extraction_provider_id text NULL REFERENCES hemou_meta.admin_ai_providers(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS ocr_provider_id text NULL REFERENCES hemou_meta.admin_ai_providers(id) ON DELETE RESTRICT;

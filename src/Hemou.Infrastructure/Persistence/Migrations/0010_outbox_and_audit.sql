CREATE SCHEMA IF NOT EXISTS hemou_meta;
CREATE SCHEMA IF NOT EXISTS audit;

CREATE TABLE hemou_meta.outbox_messages (
    id bigserial PRIMARY KEY,
    event_id uuid NOT NULL UNIQUE,
    occurred_at timestamptz NOT NULL,
    event_type text NOT NULL,
    schema_version integer NOT NULL DEFAULT 1,
    payload_json jsonb NOT NULL,
    correlation_id text NULL,
    claim_token uuid NULL,
    claimed_until timestamptz NULL,
    attempt_count integer NOT NULL DEFAULT 0,
    processed_at timestamptz NULL,
    error text NULL
);

CREATE INDEX ix_outbox_messages_unprocessed
    ON hemou_meta.outbox_messages (occurred_at, id)
    WHERE processed_at IS NULL;

CREATE TABLE hemou_meta.outbox_consumer_dedupe (
    consumer_name text NOT NULL,
    event_id uuid NOT NULL,
    processed_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (consumer_name, event_id)
);

CREATE TABLE audit.audit_entries (
    sequence_number bigint PRIMARY KEY,
    id uuid NOT NULL UNIQUE,
    occurred_at timestamptz NOT NULL,
    actor_principal text NOT NULL,
    action_type text NOT NULL,
    correlation_id text NOT NULL,
    resource_id text NOT NULL,
    source_event_id uuid NULL UNIQUE,
    payload_digest char(64) NOT NULL,
    prev_hash char(64) NOT NULL,
    entry_hash char(64) NOT NULL,
    chain_version integer NOT NULL DEFAULT 1
);

CREATE INDEX ix_audit_entries_occurred_at
    ON audit.audit_entries (occurred_at DESC);

CREATE INDEX ix_audit_entries_actor_principal
    ON audit.audit_entries (actor_principal);

CREATE INDEX ix_audit_entries_action_type
    ON audit.audit_entries (action_type);

INSERT INTO audit.audit_entries (
    sequence_number,
    id,
    occurred_at,
    actor_principal,
    action_type,
    correlation_id,
    resource_id,
    source_event_id,
    payload_digest,
    prev_hash,
    entry_hash,
    chain_version
) VALUES (
    0,
    '00000000-0000-0000-0000-000000000000',
    '2026-01-01T00:00:00.000000Z',
    'system:genesis',
    'Genesis',
    '00000000-0000-0000-0000-000000000000',
    'audit:genesis',
    NULL,
    '44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a',
    '0000000000000000000000000000000000000000000000000000000000000000',
    '208f7ccd949aa19ef6394ae3342e7b7c8a0d37519f0da09f9b45b45ffccb8ad7',
    1
);

CREATE OR REPLACE FUNCTION audit.prevent_audit_entry_mutation()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'audit.audit_entries is append-only; % operations are forbidden.', TG_OP;
END;
$$;

CREATE TRIGGER trg_audit_entries_no_update_delete
    BEFORE UPDATE OR DELETE ON audit.audit_entries
    FOR EACH ROW
    EXECUTE FUNCTION audit.prevent_audit_entry_mutation();

CREATE TRIGGER trg_audit_entries_no_truncate
    BEFORE TRUNCATE ON audit.audit_entries
    FOR EACH STATEMENT
    EXECUTE FUNCTION audit.prevent_audit_entry_mutation();

CREATE TABLE audit.audit_payloads (
    audit_entry_id uuid PRIMARY KEY REFERENCES audit.audit_entries(id),
    redacted_payload_json jsonb NOT NULL,
    expires_at timestamptz NOT NULL
);

CREATE INDEX ix_audit_payloads_expires_at
    ON audit.audit_payloads (expires_at);

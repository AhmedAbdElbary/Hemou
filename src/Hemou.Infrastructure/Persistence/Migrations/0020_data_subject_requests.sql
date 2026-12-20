CREATE SCHEMA IF NOT EXISTS identity;

CREATE TABLE IF NOT EXISTS identity.data_subject_requests (
    id uuid PRIMARY KEY,
    subject_id text NOT NULL,
    request_type text NOT NULL CHECK (request_type IN ('Export', 'Delete')),
    status text NOT NULL CHECK (status IN ('Pending', 'InProgress', 'Completed', 'Failed')),
    requested_by text NOT NULL,
    requested_at_utc timestamptz NOT NULL DEFAULT now(),
    completed_at_utc timestamptz NULL,
    failure_reason text NULL,
    reason text NULL,
    completed_steps text[] NOT NULL DEFAULT '{}'::text[]
);

CREATE INDEX IF NOT EXISTS ix_identity_data_subject_requests_subject_id
    ON identity.data_subject_requests (subject_id, requested_at_utc DESC);

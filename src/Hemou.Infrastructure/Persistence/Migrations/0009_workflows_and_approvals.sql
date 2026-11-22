CREATE SCHEMA IF NOT EXISTS workflow;

CREATE TABLE workflow.workflow_runs (
    id uuid PRIMARY KEY,
    conversation_id uuid NOT NULL,
    requester_principal text NOT NULL,
    involved_document_ids uuid[] NOT NULL DEFAULT '{}'::uuid[],
    status text NOT NULL CHECK (status IN ('Running', 'WaitingForApproval', 'Completed', 'Failed', 'Cancelled')),
    serialized_agent_state jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    row_version integer NOT NULL DEFAULT 1
);

CREATE INDEX ix_workflow_runs_conversation_id
    ON workflow.workflow_runs (conversation_id);

CREATE TABLE workflow.workflow_steps (
    id uuid PRIMARY KEY,
    workflow_run_id uuid NOT NULL REFERENCES workflow.workflow_runs(id) ON DELETE CASCADE,
    ordinal integer NOT NULL CHECK (ordinal >= 0),
    step_name text NOT NULL,
    status text NOT NULL CHECK (status IN ('Pending', 'Running', 'Completed', 'Failed', 'Skipped')),
    summary_json jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE (workflow_run_id, ordinal)
);

CREATE INDEX ix_workflow_steps_workflow_run_id
    ON workflow.workflow_steps (workflow_run_id);

CREATE TABLE workflow.approval_requests (
    id uuid PRIMARY KEY,
    workflow_run_id uuid NOT NULL REFERENCES workflow.workflow_runs(id) ON DELETE CASCADE,
    tool_name text NOT NULL,
    target_resource text NOT NULL,
    target_version_etag text NULL,
    before_state jsonb NOT NULL DEFAULT '{}'::jsonb,
    after_state jsonb NOT NULL DEFAULT '{}'::jsonb,
    final_validated_args jsonb NOT NULL DEFAULT '{}'::jsonb,
    edited_args jsonb NULL,
    involved_document_ids uuid[] NOT NULL DEFAULT '{}'::uuid[],
    requester_principal text NOT NULL,
    approver_principal text NULL,
    executor_principal text NULL,
    status text NOT NULL CHECK (status IN (
        'Pending',
        'ReconfirmationRequired',
        'DispatchPending',
        'AwaitingReauthorization',
        'Executed',
        'Rejected',
        'Expired',
        'Failed'
    )),
    idempotency_key text NOT NULL,
    payload_hash char(64) NOT NULL,
    execution_intent_recorded_at timestamptz NULL,
    dispatch_attempted_at timestamptz NULL,
    expires_at timestamptz NOT NULL,
    decided_at timestamptz NULL,
    executed_at timestamptz NULL,
    decision_note text NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    row_version integer NOT NULL DEFAULT 1,
    CONSTRAINT uq_approval_requests_idempotency_key UNIQUE (idempotency_key)
);

CREATE INDEX ix_workflow_approval_requests_workflow_run_id
    ON workflow.approval_requests (workflow_run_id);

CREATE INDEX ix_workflow_approval_requests_status_expires_at
    ON workflow.approval_requests (status, expires_at);

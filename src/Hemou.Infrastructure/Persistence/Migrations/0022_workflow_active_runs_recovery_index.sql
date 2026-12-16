CREATE INDEX IF NOT EXISTS ix_workflow_runs_active_updated_at
    ON workflow.workflow_runs (updated_at ASC)
    WHERE status IN ('Running', 'WaitingForApproval');

CREATE TABLE IF NOT EXISTS hemou_meta.retrieval_cache_state (
    id integer PRIMARY KEY CHECK (id = 1),
    epoch bigint NOT NULL DEFAULT 1,
    updated_at timestamptz NOT NULL DEFAULT now()
);

INSERT INTO hemou_meta.retrieval_cache_state (id, epoch, updated_at)
VALUES (1, 1, now())
ON CONFLICT (id) DO NOTHING;

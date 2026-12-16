CREATE INDEX IF NOT EXISTS ix_workflow_runs_active_updated_at
    ON workflow.workflow_runs (updated_at ASC)
    WHERE status IN ('Running', 'WaitingForApproval');

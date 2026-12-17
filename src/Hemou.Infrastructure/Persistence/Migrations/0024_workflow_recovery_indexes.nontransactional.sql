CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_workflow_runs_active_updated_at
    ON workflow.workflow_runs (updated_at ASC)
    WHERE status IN ('Running', 'WaitingForApproval');

CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_approval_requests_status_updated_at
    ON workflow.approval_requests (status_updated_at ASC, id ASC);

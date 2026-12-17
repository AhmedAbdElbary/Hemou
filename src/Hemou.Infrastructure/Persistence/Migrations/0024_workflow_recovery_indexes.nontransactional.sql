DROP INDEX CONCURRENTLY IF EXISTS workflow.ix_workflow_runs_active_updated_at;

CREATE INDEX CONCURRENTLY ix_workflow_runs_active_updated_at
    ON workflow.workflow_runs (updated_at ASC)
    WHERE status IN ('Running', 'WaitingForApproval');

DROP INDEX CONCURRENTLY IF EXISTS workflow.ix_approval_requests_status_updated_at;

CREATE INDEX CONCURRENTLY ix_approval_requests_status_updated_at
    ON workflow.approval_requests (status_updated_at ASC, id ASC);

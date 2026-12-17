UPDATE workflow.approval_requests
SET status_updated_at = COALESCE(executed_at, decided_at, execution_intent_recorded_at, created_at)
WHERE status_updated_at IS DISTINCT FROM COALESCE(executed_at, decided_at, execution_intent_recorded_at, created_at);

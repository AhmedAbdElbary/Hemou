CREATE SCHEMA IF NOT EXISTS conversation;
CREATE SCHEMA IF NOT EXISTS evaluation;

CREATE TABLE conversation.message_feedback (
    id uuid PRIMARY KEY,
    message_id uuid NOT NULL REFERENCES conversation.messages(id) ON DELETE CASCADE,
    user_principal text NOT NULL,
    rating text NOT NULL CHECK (rating IN ('ThumbsUp', 'ThumbsDown')),
    reason_tag text NULL,
    comment text NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE (message_id, user_principal)
);

CREATE INDEX ix_message_feedback_message_id
    ON conversation.message_feedback (message_id);

CREATE TABLE evaluation.eval_runs (
    id uuid PRIMARY KEY,
    run_at timestamptz NOT NULL,
    mode text NOT NULL CHECK (mode IN ('Smoke', 'Full')),
    dataset_version text NOT NULL,
    model_name text NOT NULL,
    prompt_version text NOT NULL,
    index_version text NOT NULL,
    metrics_json jsonb NOT NULL,
    status text NOT NULL CHECK (status IN ('Running', 'Completed', 'Failed')),
    regression_detected boolean NOT NULL DEFAULT false
);

CREATE INDEX ix_eval_runs_run_at
    ON evaluation.eval_runs (run_at DESC);

CREATE TABLE evaluation.eval_results (
    id uuid PRIMARY KEY,
    eval_run_id uuid NOT NULL REFERENCES evaluation.eval_runs(id) ON DELETE CASCADE,
    question_id text NOT NULL,
    metrics_json jsonb NOT NULL,
    passed boolean NOT NULL,
    UNIQUE (eval_run_id, question_id)
);

CREATE INDEX ix_eval_results_eval_run_id
    ON evaluation.eval_results (eval_run_id);

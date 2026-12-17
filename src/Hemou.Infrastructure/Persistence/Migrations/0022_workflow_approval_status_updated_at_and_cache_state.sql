ALTER TABLE workflow.approval_requests
    ADD COLUMN IF NOT EXISTS status_updated_at timestamptz NOT NULL DEFAULT now();

CREATE TABLE IF NOT EXISTS hemou_meta.retrieval_cache_state (
    id integer PRIMARY KEY CHECK (id = 1),
    epoch bigint NOT NULL DEFAULT 1,
    updated_at timestamptz NOT NULL DEFAULT now()
);

INSERT INTO hemou_meta.retrieval_cache_state (id, epoch, updated_at)
VALUES (1, 1, now())
ON CONFLICT (id) DO NOTHING;

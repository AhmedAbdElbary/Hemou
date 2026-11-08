# ADR-0005: PostgreSQL FOR UPDATE SKIP LOCKED Durable Ingestion Queue

- **Status:** Accepted
- **Date:** 2026-11-30

## Context
Ingestion jobs must survive API/worker restarts, prevent duplicate concurrent jobs per source, avoid two workers claiming the same job, and recover from mid-job crashes without introducing an external message broker in M1.

## Decision
Persist `IngestionJob` rows in `knowledge.ingestion_jobs` with a partial unique index `ON (source) WHERE status IN ('Queued', 'Running')`. Workers claim jobs using `SELECT ... WHERE status = 'Queued' OR (status = 'Running' AND heartbeat_at < @staleCutoff) ORDER BY requested_at FOR UPDATE SKIP LOCKED LIMIT 1`. An in-memory bounded `Channel<bool>` (`IngestionWakeupChannel`) acts only as a low-latency wake-up hint.

## Consequences
- Zero extra infrastructure beyond PostgreSQL.
- Guaranteed single active job per source and automatic crash recovery via stale heartbeat reclamation.

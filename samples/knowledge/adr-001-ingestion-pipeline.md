# ADR-001: Durable Ingestion Pipeline

## Status
Accepted

## Context
Engineering documents must be stored safely at L0 regardless of format support, parsed into structured L2 blocks, and indexed atomically with their access control lists.

## Decision
Original bytes are stored in a SHA-256 content-addressed blob store. Ingestion jobs are queued in PostgreSQL and claimed with `FOR UPDATE SKIP LOCKED`. Knowledge documents and Retrieval chunk projections commit atomically in a single unit-of-work transaction.

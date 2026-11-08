# ADR-0003: CQRS Persistence with EF Core Write, Dapper Read, and DbUp Migrations

- **Status:** Accepted
- **Date:** 2026-11-30

## Context
Write operations mutate rich aggregates (`Document`, `StoredBlob`, `IngestionJob`) with domain invariants, while read/search operations require dynamic filtering, sorting, and future hybrid vector/FTS queries. Additionally, Knowledge and Retrieval projections must commit atomically in PostgreSQL (Decision X1).

## Decision
1. **DbUp (`dbup-postgresql`)** is the sole owner of DDL schema migrations via embedded SQL scripts (`hemou_meta.schemaversions`). EF Core never generates migrations.
2. **EF Core + Npgsql** persists write-side aggregates mapped to per-context PostgreSQL schemas (`knowledge.*`).
3. **Dapper** executes parameterized read-side queries (`IDbConnectionFactory`) and projection writes (`PostgresRetrievalProjectionWriter` in `retrieval.*`).
4. **Shared `EfCoreUnitOfWork` + `IDbSession`** opens a single `NpgsqlConnection`/`NpgsqlTransaction` per scope so EF Core writes and Dapper projection writes commit or roll back atomically (Decision X1).

## Consequences
- Full SQL control for pgvector, generated `tsvector`, GIN indexes, and `FOR UPDATE SKIP LOCKED`.
- Architecture tests verify EF Core mappings align with DbUp `information_schema` and forbid cross-context SQL references.

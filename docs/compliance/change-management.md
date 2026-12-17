# Change Management

**Controls:** ISO 27001 `A.8.32`, `A.8.25`, `A.8.29` | SOC 2 `CC8.1`

## Standard Change Workflow

1. **Pull Request & Peer Review:** All changes to `develop` / `main` must enter via a Pull Request with at least one peer review. Direct pushes to protected release branches are prohibited.
2. **Automated CI Gates:** Every PR must pass:
   - `dotnet build Hemou.slnx -warnaserror` (zero warnings/errors)
   - `Hemou.Architecture.Tests` (layering, bounded-context isolation, schema conventions, no nested types)
   - Unit, Infrastructure (Testcontainers), API, and Security test suites
   - `gitleaks` secret scan and license compliance check (permissive licenses only)
3. **Tagged Releases:** Production releases are built from annotated Git tags (e.g., `v1.0.0`) with pinned container image digests and release notes. See [`../runbooks/deploy.md`](../runbooks/deploy.md).
4. **Rollback:** If a release degrades SLOs or fails post-deploy health checks, execute [`../runbooks/rollback.md`](../runbooks/rollback.md).

## Database Schema Changes (DbUp Forward-Only)

- **Single Schema Owner:** All schema changes are authored as forward-only numbered SQL scripts in `src/Hemou.Infrastructure/Persistence/Migrations/`. EF Core never generates or applies migrations.
- **Pre-Migration Backup Gate:** Production upgrades require `Hemou:Database:PreMigrationBackupRequired=true` and a verified database snapshot/PITR checkpoint before DbUp executes (`../runbooks/backup-restore.md`).
- **Pre-Flight Validation:** `DatabasePreflightChecker` verifies PostgreSQL major version compatibility, `pgvector` availability, TLS connection state, and least-privilege role before serving traffic.

# ADR 0015: Production Readiness, Permissive Observability, and DSR/Audit Reconciliation

- **Status:** Accepted
- **Date:** 2026-12-02
- **Milestone:** M11 (`v1.0.0`)

## Context

M11 takes Hemou to a medium-scale production deployment (`PRD-OPS-1`–`3`, `NFR-AVAIL-1`, `NFR-DR-1`) and adds GDPR-style data subject requests and ISO 27001 / SOC 2 evidence (`COMP-1`, `COMP-2`). Fully local offline mode must stay first-class, and the repository stays permissive-licensed only.

## Decisions

### 1. Single-VM Docker Compose + managed PostgreSQL, same images as local mode
- Production runs one application VM with Docker Compose (API, web, TLS reverse proxy, optional Ollama/vLLM or a hosted model) against a **managed PostgreSQL** service with `pgvector`, HA, and point-in-time recovery (PITR), plus off-host S3-compatible blob storage.
- `docker-compose.yml` is the shared base. `docker-compose.local.yml` adds containerized PostgreSQL 17 + `pgvector`, Ollama, the Keycloak dev realm, and local/SeaweedFS storage. `docker-compose.prod.yml` removes local data services and puts Caddy in front. Both overlays use the **same digest-pinned images**. Only configuration and Compose profile differ (`Hemou:Deployment:Mode` = `Local` | `Production`).
- Kubernetes, multi-region, and multi-VM HA are out of scope. The app VM is a documented single point of failure. Container health checks + `restart: unless-stopped` handle process crashes; scripted VM re-provisioning covers host loss within the 2 h RTO. Managed PITR gives RPO ≤ 15 min.

### 2. TLS and container hardening
- **Caddy** (Apache-2.0) is the only public entry point: TLS 1.2/1.3 only, HSTS, HTTP→HTTPS redirect, ACME or mounted certificates (`Hemou:Tls:CertificateSource`).
- Every third-party image is pinned by `sha256` digest. Hemou's own images (`hemou/api`, `hemou/web`, `hemou/caddy`) are built locally and tagged `hemou/*:1.0.0`. CI (`.github/workflows/ci.yml`) currently only builds the API and web images to check they compile; it does **not** push to a registry or produce digests. Replacing the `hemou/*:1.0.0` tags with registry `@sha256:...` digests is a manual release-publish step, deferred until a container-registry publish job is configured. App containers run as a numeric non-root user with a read-only root filesystem, explicit `tmpfs`/volume mounts, `cap_drop: [ALL]`, and `no-new-privileges`.
- Caddy also runs non-root (UID 1000, read-only root FS, cap_drop: [ALL] with **no** NET_BIND_SERVICE, no-new-privileges). It uses the derived image `docker/caddy/Dockerfile` (`hemou/caddy:1.0.0`), built from the digest-pinned `caddy:2.9-alpine`. The upstream `/usr/bin/caddy` carries a `security.capability` file capability (`cap_net_bind_service`), so under `cap_drop: [ALL]` + `no-new-privileges` the kernel refuses to exec it (`operation not permitted`). The derived image re-copies the binary without that xattr. It listens on unprivileged 8080/8443 (http_port/https_port in the Caddyfile); the prod overlay maps host 80/443 to them. A one-shot caddy-volume-init container (CHOWN + DAC_READ_SEARCH only) hands the root-created named volumes /data and /config to that UID before Caddy starts.
- The API image adds the distro `git` package for Track B repository sync, and Track B workspaces/snapshots live on the writable `hemou_code_knowledge_data` volume, so the root filesystem stays read-only.
- Secrets come from environment variables or secret files. Rotation is a runbook procedure (`docs/runbooks/secret-rotation.md`), not a vault product.

### 3. Fail-fast production configuration and database preflight
- `ProductionConfigStartupValidator` runs before the host serves traffic. Outside `Development` it rejects dev auth gates, `RequireHttpsMetadata=false` (sole exception: `Mode=Local` plus the explicit `Hemou:Deployment:AllowInsecureOidcMetadataInLocalMode=true` opt-in set only by the local Compose overlay for its in-network HTTP Keycloak), non-HTTPS authorities in Production mode, wildcard/empty/non-HTTPS CORS origins, missing or weak DB `SSL Mode`, known default secrets, and disabled HSTS. Violations list config keys only, never values.
- `DatabasePreflightChecker` verifies the PostgreSQL major version, `pgvector` availability, TLS on the live connection, and (in Production mode) a non-superuser role before DbUp runs.
- DbUp stays forward-only. When `Hemou:Database:PreMigrationBackupRequired` is on and scripts are pending, a **pre-migration backup gate** requires a fresh backup marker written by `scripts/ops/pre-migration-backup.sh`. The prod overlay turns the gate on, and the validator rejects `Hemou:Persistence:RunMigrationsOnStartup=true` without `PreMigrationBackupRequired=true` in every mode except the demo-only `Local` mode.

### 4. Permissive-only observability
- OpenTelemetry Collector → Prometheus + Alertmanager (Apache-2.0), with Pushgateway (Apache-2.0) for backup and certificate metrics, and Aspire Dashboard (MIT) or Perses (Apache-2.0) for dashboards.
- Alert rules cover multi-window 99.9% error-budget burn rate, HTTP 5xx, search p95, outbox/ingestion queue depth, ingestion failures, TLS certificate expiry, and backup age/failure. Rules are unit-tested with `promtool`.
- The permissive-only rule covers Hemou's application dependencies (NuGet, npm) and the service images it bundles (Caddy, Prometheus, Alertmanager, Pushgateway, OTel Collector, Aspire Dashboard, PostgreSQL/pgvector, Keycloak, SeaweedFS, Ollama, JMeter). Base OS layers and runtime packages inside those images carry their normal upstream licenses (for example Debian/Ubuntu/Alpine packages such as `git` under GPLv2, and the Eclipse Temurin JDK under GPLv2 with the Classpath Exception); they are used unmodified as separate programs and are not linked into Hemou code.
- **Grafana (AGPL-3.0) is never bundled.** Operators may point their own Grafana at Prometheus. k6 (AGPL-3.0) is mentioned only as an optional external tool; Apache JMeter (Apache-2.0) is the bundled load-test tool. NBomber is not used.

### 5. DSR delete reconciled with the hash-chained audit log
- `DataSubjectRequest` is an `Identity & Access` aggregate. Non-admin callers act only on themselves; `Admin` acting for another subject is always audited.
- Delete coordinates other contexts through the M6 outbox (`UserDataDeletionRequestedV1`) instead of writing their tables directly:
  - **Delete** conversations, messages, feedback, and non-evidential workflow/approval records; **pseudonymize** the actor on records retained as evidence.
  - **Redact** M2 personal-data fields (`IsPersonalData`) in derived metadata and the retrieval projection in one unit of work (Decision X1).
  - **Retain** original blobs as source records under the retention policy.
  - **Audit:** delete only the subject's `audit_payloads` rows and append a tombstone entry under the chain advisory lock, the same way `AuditRetentionWorker` already does. `audit_entries` envelopes are never deleted, so `VerifyAuditChain` stays valid and reports tombstoned payloads as expired/unavailable.

### 6. Access review evidence
- `GenerateAccessReviewReportQuery` (Admin-only) exports role/permission and principal/ACL snapshots from data Hemou actually stores. Each export is recorded in the audit chain (`AccessReviewExportedV1`).

## Consequences

- Production startup is stricter: misconfigured deployments fail on boot instead of running insecurely.
- Operators must run the pre-migration backup script before upgrades when the gate is enabled.
- A single app VM cannot by itself guarantee 99.9% during host loss; this risk is documented in `docs/capacity-and-sizing.md` and the DR runbook.

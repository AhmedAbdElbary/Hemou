# Milestone 11 — Production Readiness

**Release tag:** `v1.0.0`  
**Branch:** `feature/m11-production-readiness`  
**PRD reference:** `docs/PRD.md` (§2, §3, §4, §7, §10, §11)

---

## 1. Target

- **Goal & business value:** Harden Hemou for reliable, auditable, medium-scale production deployment on a single application VM with Docker Compose plus a managed PostgreSQL service—while keeping fully local offline mode a first-class citizen built from the exact same container images. Deliver TLS everywhere, permissive-licensed SLO monitoring and alerting, tested backup/restore and DR procedures, GDPR-style data subject request (DSR) export/delete reconciled with the M6 immutable audit chain, ISO 27001 / SOC 2-friendly operational controls, load-tested capacity sizing, and the final `v1.0.0` portfolio sign-off (`PG-1`–`PG-8`).
- **User stories covered:** Operationalizes `US-1`–`US-7` for production use and fulfills portfolio/release goals `PG-1`–`PG-8`.
- **In-scope PRD requirement IDs (primary owner):**
  - `PRD-OPS-1` (production single-VM Compose + managed PostgreSQL deployment parity with first-class fully local mode; configurable model hosting — Ollama/vLLM self-hosted default or hosted providers)
  - `PRD-OPS-2` (TLS everywhere, secret-file/env-var rotation without requiring a vault product, hardened non-root/read-only/digest-pinned containers, enforced production configuration checklist disabling dev gates)
  - `PRD-OPS-3` (permissive-licensed observability & alerting: OpenTelemetry → Prometheus + Alertmanager [Apache-2.0] + Aspire Dashboard or Perses [Apache-2.0]; operational runbooks; release procedure; forward-only DbUp upgrade safety)
  - `NFR-AVAIL-1` (production 99.9% availability target at medium scale — up to 500 users, ~500k documents; managed DB HA; app VM SPOF mitigations; load test and VM sizing guidance; documented relaxed local-mode targets)
  - `NFR-DR-1` (production RPO ≤ 15 min via managed PostgreSQL PITR, RTO ≤ 2 h via scripted VM re-provisioning and verified restore; local mode scheduled logical dumps / WAL archiving + restore runbook)
  - `COMP-1` (GDPR-style DSR export and delete for conversations, feedback, and personal data fields, reconciled with the M6 immutable hash-chained audit log via payload separation and retention tombstones)
  - `COMP-2` (ISO 27001 / SOC 2-friendly operational controls: access review role reports, PR/release change management, CI/release/audit evidence collection, vulnerability management cadence, backup/restore test records, incident response runbook, data retention policy)
  - `PG-1`–`PG-8` (final `v1.0.0` portfolio sign-off: public release polish, final showcase GIFs/screenshots, architecture & ADR index, complete documentation, CI verification)
- **Extended PRD requirement IDs:**
  - `FR-AUD-1`, `FR-AUD-2`, `NFR-PRIV-1` (M6): extended with DSR export/delete endpoints, audit payload tombstoning, and compliance evidence exports.
  - `NFR-SEC-1`, `NFR-SEC-3` (M7/M1): extended with production TLS termination, container hardening, secret rotation runbooks, and startup enforcement that dev gates are disabled outside Development.
  - `NFR-PORT-1` (M7): extended to verify production-mode and local-mode parity from identical immutable container images.
- **Explicitly out of scope:**
  - Kubernetes / Helm / container orchestrators beyond Docker Compose.
  - Multi-region active-active or multi-tenant SaaS architectures.
  - Signed container images / cosign / SBOM generation (not selected).
  - Bundling AGPL-licensed monitoring tools (e.g., Grafana — kept strictly as an optional external bring-your-own tool, never shipped in this repository).
  - Any product features beyond `docs/PRD.md`.

---

## 2. Entry criteria and dependencies

- **Earlier milestones:** `M0`–`M10` (`v0.1.0`–`v0.11.0`) merged on `develop`, with M6 payload-separated hash-chained audit log, M7 OWASP ASVS 4.0.3 L2 baseline & SeaweedFS S3-compatible blob store, and M10 GraphRAG all green.
- **Infrastructure:**
  - **Production topology:** One application VM running Docker Compose (API, Angular web static server, background workers, TLS reverse proxy such as Caddy [Apache-2.0] or Nginx [BSD-2-Clause], and either local Ollama / remote GPU vLLM or a hosted AI provider) connected over private networking with TLS to a **managed PostgreSQL** service (`pgvector` extension available, major version compatible with the pinned schema, HA enabled, automated PITR enabled) and off-host or replicated S3-compatible blob storage.
  - **Fully local topology (first-class):** Same container images via local Compose profile with containerized PostgreSQL 17 + `pgvector`, local filesystem or SeaweedFS (Apache-2.0) blob store, local Ollama models, and scheduled local/off-host backups — zero cloud dependencies.
- **Monitoring stack (permissive licenses only):** OpenTelemetry Collector (Apache-2.0), Prometheus (Apache-2.0), Alertmanager (Apache-2.0), and .NET Aspire Dashboard (MIT) or Perses (Apache-2.0) for dashboards.
- **Test harnesses:** Load testing tool: **Apache JMeter** (Apache-2.0) as the bundled/default tool (`k6` [AGPLv3] may be mentioned only as an optional external tool, never bundled in this repository or its images), plus a TLS scanner and a containerized chaos/restore test harness.

---

## 3. Procedure

| Commit | Purpose | Areas / projects touched | New contracts / types (names & responsibilities) | Config keys | Tests to add | Size flag |
| :---: | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | **Production & local deployment parity + container hardening** | `docker/`, `docker-compose.yml`, `docker-compose.prod.yml`, `docker-compose.local.yml`, `Hemou.Api` | Hardened multi-stage Dockerfiles (non-root UID/GID, read-only root filesystem with explicit writable temp/data mounts, pinned base image digests); TLS reverse proxy service (automatic ACME or mounted certificate files, HSTS, modern TLS 1.2+/1.3 cipher policy); `ProductionConfigStartupValidator` (fails fast at startup outside Development if dev auth gates, insecure DB TLS mode, default passwords, or unconfigured CORS/origins are active) | `Hemou:Deployment:Mode` (`Local` \| `Production`), `Hemou:Database:RequireTls`, `Hemou:Tls:CertificateSource` (`Acme` \| `Mounted`), `Hemou:Ai:HostingMode` (`Ollama` \| `Vllm` \| `Hosted`) | Unit & API startup tests proving production config checklist rejects dev gates, weak/missing TLS settings, or default secrets; container smoke tests verifying non-root user and read-only root FS | ⚠️ >5 config/compose files |
| **C2** | **Managed PostgreSQL & DbUp forward-only migration safety** | `Hemou.Infrastructure`, `scripts/db/`, `docs/runbooks/` | `DatabasePreflightChecker` (verifies `pgvector` extension availability, pinned Postgres major/minor version compatibility, TLS connection state, and non-superuser least-privilege role); scripted pre-migration backup gate before running DbUp forward-only migrations | `Hemou:Database:ExpectedPgMajorVersion`, `Hemou:Database:RequirePgVector`, `Hemou:Database:PreMigrationBackupRequired` | Integration tests (Testcontainers) verifying preflight rejects missing `pgvector`, unsupported Postgres version, or unencrypted connection in production mode; forward-only migration idempotency test | ≤5 prod files |
| **C3** | **SLOs, Prometheus/Alertmanager alerting & permissive dashboards** | `docker/observability/`, `Hemou.Api`, `docs/observability/` | OTel Collector pipeline exporting metrics to Prometheus (Apache-2.0) and alerts to Alertmanager (Apache-2.0); dashboard definitions for Aspire Dashboard (MIT) / Perses (Apache-2.0); alert rule definitions for availability (99.9% error-budget burn), search/chat latency, HTTP 5xx error rate, ingestion/outbox queue depth, ingestion failures, TLS certificate expiry, and backup job failures | `Hemou:Observability:MetricsExportEnabled`, `Hemou:Observability:AlertmanagerUrl`, `Hemou:Slo:AvailabilityTarget` (`0.999`), `Hemou:Slo:SearchP95Ms` (`500`) | Integration test verifying Prometheus scrapes Hemou OTel metrics and Alertmanager evaluates synthetic alert rules (error rate, queue depth, cert expiry, backup failure) cleanly | ⚠️ >5 config/rule files |
| **C4** | **Backup, restore & DR automation (production + local)** | `scripts/ops/`, `docs/runbooks/` | Parameterized scripts and runbooks for: (a) production managed-DB PITR verification, off-host blob backup sync, and scripted single-VM re-provisioning within the 2 h RTO; (b) local-mode scheduled logical dumps and/or WAL archiving to a local or off-host target plus automated restore verification; backup health metric emitter | `Hemou:Backup:ScheduleCron`, `Hemou:Backup:TargetPathOrBucket`, `Hemou:Backup:RetentionDays`, `Hemou:Backup:MaxAgeAlertHours` | Automated backup & restore test in a clean container verifying full DB + blob recovery and data integrity; chaos test killing API/worker containers to verify health-check auto-restart | ≤5 prod files |
| **C5** | **GDPR-style DSR export & delete (`COMP-1`)** | `Hemou.SharedKernel`, `Hemou.Domain`, `Hemou.Application`, `Hemou.Infrastructure`, `Hemou.Api`, `web/` | `DataSubjectRequest` aggregate in `Identity & Access` (tracks `Export` / `Delete` requests, subject principal ID, requester, status, completion timestamp); `ExportUserDataCommand` (exports a user's conversations, messages, feedback, and tagged personal data fields); `DeleteUserDataCommand` enforcing the 4-part DSR scope: **(1) DELETE** user-generated data (conversations, messages, feedback, expired DSR records after retention, and the user's `ApprovalRequest`/`WorkflowRun` records not needed as evidence — otherwise pseudonymize the actor); **(2) REDACT** tagged personal-data fields referring to the subject in derived document metadata (M2 PII tags, e.g. drawn/checked names) and in the search projection atomically (per X1); **(3) RETAIN** original files in the blob store as source records under the documented retention policy; **(4) AUDIT** delete matching `audit_payloads` and append a retention/tombstone event while keeping the M6 hash chain valid. Authorization: users can export/delete only their own data; `Admin` can act for any user (audited). Angular DSR panel | `Hemou:Privacy:DsrExportMaxAgeHours`, `Hemou:Privacy:DsrRecordRetentionDays`, `Hemou:Privacy:AuditTombstoneReasonCode` | End-to-end integration tests: self-export contains only the user's data; another user's DSR request is denied (`403`); `Admin` acting for a user succeeds and is audited; delete removes conversations/feedback, pseudonymizes retained approval/workflow actors, redacts derived metadata reflected in search results, retains original blobs, and `VerifyAuditChainCommand` returns **chain valid; payload expired/unavailable** | ⚠️ ~6 prod files |
| **C6** | **ISO 27001 / SOC 2 controls & compliance evidence (`COMP-2`)** | `Hemou.Application`, `Hemou.Api`, `docs/compliance/`, `.github/` | `GenerateAccessReviewReportQuery` (exports current user-to-role and group-to-ACL membership snapshots for periodic access reviews); compliance documentation pack: data retention policy, vulnerability management cadence, change management checklist (PR + review + tagged release), incident response runbook, evidence collection guide (CI logs, release notes, audit exports, backup/restore test records) | `Hemou:Compliance:AccessReviewExportEnabled`, `Hemou:Compliance:RetentionPolicyVersion` | API integration test verifying only `Admin` can export access review reports and that the export is itself recorded in the M6 audit log | ≤5 prod files |
| **C7** | **Medium-scale capacity load test, operational runbooks & `v1.0.0` portfolio sign-off (`PG-1`–`PG-8`)** | `tests/Hemou.LoadTests/`, `docs/runbooks/`, `docs/architecture/`, `docs/configuration.md`, `README.md` | Medium-scale load-test suite using **Apache JMeter** (Apache-2.0) (simulating up to 500 concurrent/active users, defined query QPS, and document ingestion rate against ~500k-document capacity assumptions; `k6` noted only as an optional external tool); complete runbooks (deploy, rollback, backup/restore, DR drill, key/secret rotation, model swap, incident response); `v1.0.0` release procedure; final portfolio showcase assets (`PG-1`–`PG-8` verification) | `Hemou:LoadTest:TargetUsers` (`500`), `Hemou:LoadTest:TargetDocuments` (`500000`), `Hemou:LoadTest:SustainedQps` | Load test report with hardware profile, concurrency, warm-up, SLO window, p50/p95/p99 latencies, error rate, and VM sizing guidance; full CI green across unit, integration, security, architecture, and e2e suites | ⚠️ >5 test/doc files |

---

## 4. Domain design

| Aspect | Specification |
| :--- | :--- |
| **Bounded contexts touched** | **`Identity & Access`** (`COMP-1` `DataSubjectRequest` aggregate for subject identity/rights + `COMP-2` access review role membership reports), **`Conversation`** (deletes user conversations, messages, feedback), **`Workflow`** (deletes user `ApprovalRequest`/`WorkflowRun` records not needed as evidence, or pseudonymizes the actor when retained as evidence), **`Knowledge` + `Retrieval`** (redacts M2 PII-tagged personal fields in derived metadata and search projections atomically per X1; original files remain in the blob store under the retention policy), and **`Audit`** (deletes separated `audit_payloads` and appends a retention tombstone while preserving the hash chain). Startup config validation, DB preflight, observability, and backup/DR are **infrastructure / composition concerns**, not a bounded context. |
| **Aggregates & invariants** | **`DataSubjectRequest`** (`Identity & Access`, introduced in M11): tracks `RequestId`, `SubjectUserId`, `RequestType` (`Export` \| `Delete`), `RequestedBy`, `Status` (`Pending` \| `Completed` \| `Failed`), and `CompletedAtUtc`. **Invariants:** non-admin callers may act only on their own `SubjectUserId` (`Admin` actions on another subject are always audited); a `Delete` request must never delete `audit_entries` rows or break the M6 hash chain (only separated `audit_payloads` are removed and a retention tombstone is appended); original blob files are retained under the documented retention policy. |
| **Value objects** | `DsrRequestId`, `DsrRequestType`, `DsrStatus`, `AccessReviewSnapshot`. *(Infrastructure-only contracts: `DatabasePreflightResult`, `ProductionConfigValidationResult`.)* |
| **Domain & integration events** | Domain events (`Identity & Access`): `DataSubjectExportCompleted`, `DataSubjectDeletionCompleted`, `AccessReviewExported`. Integration events (via M6 outbox): `UserDataDeletionRequestedV1` (`Identity & Access -> Conversation`, `Workflow`, `Knowledge`, `Audit`) and `AuditPayloadTombstonedV1` (`Audit`). |
| **Commands / Queries (Mediator)** | Commands: `ExportUserDataCommand`, `DeleteUserDataCommand`. Queries: `GetDataSubjectRequestQuery`, `GenerateAccessReviewReportQuery`. |
| **Repositories (EF Core write)** | `IDataSubjectRequestRepository` (`Identity & Access`). |
| **Context boundary rules** | `Identity & Access` never directly mutates `Conversation`, `Workflow`, `Knowledge`, `Retrieval`, or `Audit` tables—it coordinates deletion and redaction via `UserDataDeletionRequestedV1` through the M6 outbox with atomic consumer deduplication. Within `Knowledge` + `Retrieval`, derived metadata redaction updates `Retrieval`'s projection atomically in the same UoW transaction (Decision X1). `Audit` remains the sole owner of `audit_entries` and `audit_payloads`. Enforced by `Hemou.Architecture.Tests`. |

---

## 5. Workflow

### (a) Production vs. local deployment & DR runtime flow

```mermaid
flowchart TB
    Users["Users / Browsers"] -->|"HTTPS (TLS 1.2+/1.3)"| Proxy["TLS Reverse Proxy (ACME / Certs)"]
    Proxy --> Web["Angular Web (Non-root, Read-only FS)"]
    Proxy --> Api["Hemou.Api + Workers (Non-root, Hardened)"]
    Api -->|"Private Network + TLS"| PgProd["Managed PostgreSQL + pgvector (HA + PITR)"]
    Api -->|"S3-compatible (Off-host / Replicated)"| BlobProd["Blob Store"]
    Api -->|"Configurable Hosting"| Model["Ollama / GPU vLLM / Hosted Provider"]
    Api -->|"OTLP"| Otel["OTel Collector (Apache-2.0)"]
    Otel --> Prom["Prometheus + Alertmanager (Apache-2.0)"]
    Otel --> Dash["Aspire Dashboard / Perses (Apache-2.0)"]
    LocalProfile["Local Compose Profile (Same Images)"] -.->|"Config + Profile Switch"| Api
    LocalProfile -.->|"Container PG + Local/SeaweedFS + Scheduled Dumps"| LocalStore["Local Offline Stack"]
```

### (b) Delivery workflow

```mermaid
flowchart LR
    T["Teacher explains production ops, DR, GDPR/SOC2 & release gating"]
    L["Learner hands M11 spec to Implementing Agent"]
    A["Agent works on feature/m11-production-readiness (C1–C7)"]
    R["Review session (ops, security, license & compliance audit)"]
    F["Fixes"]
    PR["PR to develop + v1.0.0 release candidate checks"]
    Tag["Release tag v1.0.0"]
    T --> L --> A --> R --> F --> PR --> Tag
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Reviews production topology, SPOF trade-offs, compliance scope, and runs the final `v1.0.0` demo and DR drill. |
| **Teacher / Coordinator** | Explains single-VM + managed DB trade-offs, RPO/RTO mechanics, GDPR audit reconciliation, and signs off `PG-1`–`PG-8`. |
| **Implementing agent** | Implements C1–C7 with permissive-only tooling, hardened Compose configs, DSR/access-review features, load tests, and runbooks. |
| **Reviewer** | Audits license compliance (no AGPL bundled), TLS/container hardening, dev-gate enforcement, DSR chain integrity, and DR drill evidence. |

---

## 6. Acceptance criteria

| ID | Criterion (Given / When / Then) | PRD IDs | Verification |
| :---: | :--- | :--- | :--- |
| **AC-M11-1** | **Given** the same pinned container images for API, web, and workers, **When** deployed in **production mode** (single VM Docker Compose + managed PostgreSQL with `pgvector`, private networking, and TLS) and in **fully local mode** (local Compose profile with containerized Postgres, local/SeaweedFS blob store, and Ollama, zero cloud credentials), **Then** both modes pass health checks, ingestion, and cited chat with only configuration and Compose-profile differences, and model hosting switches cleanly between Ollama, optional vLLM, and a hosted provider via configuration. | `PRD-OPS-1`, `NFR-PORT-1` | Integration / deployment parity test, manual demo |
| **AC-M11-2** | **Given** the production Compose stack, **When** inspected by a TLS scanner, container security check, and startup validation test, **Then** all external traffic terminates at the reverse proxy over TLS 1.2+/1.3 with HSTS, DB connections require TLS, containers run non-root with read-only root filesystems (explicit writable mounts only) and pinned digests, secrets load from env/secret files with documented rotation, and startup fails fast if any Development auth gate or default secret is enabled. | `PRD-OPS-2`, `NFR-SEC-1`, `NFR-SEC-3` | TLS scan, production config checklist test, container smoke test |
| **AC-M11-3** | **Given** the permissive-licensed observability stack (OTel Collector, Prometheus, Alertmanager, and Aspire Dashboard or Perses — zero AGPL Grafana bundled), **When** synthetic failures are triggered (99.9% availability **error-budget burn-rate** breach, elevated HTTP 5xx, search latency breach, growing outbox/ingestion queue, ingestion failure, expiring TLS cert, stale backup metric), **Then** every configured alert rule (including the error-budget burn-rate alert) fires in Alertmanager, metrics/traces appear in the dashboard without document/prompt leakage, and the DbUp pre-migration backup gate blocks unbacked-up schema upgrades. | `PRD-OPS-3`, `NFR-OBS-1` | Integration test, alert rule evaluation test |
| **AC-M11-4** | **Given** an Apache JMeter (Apache-2.0) medium-scale load test targeting up to **500 users** and capacity assumptions for **~500k documents** (explicitly documenting hardware, VM sizing, QPS, ingestion rate, warm-up, sampling, and SLO measurement windows: 30-day rolling availability window + sustained-load measurement window), plus a chaos test killing the API and worker containers mid-flight, **Then** the system meets concrete SLO targets — **search p95 < 500 ms** (excluding LLM), **CPU TTFT p95 < 8 s** (or **GPU < 3 s** when a GPU profile is used), **HTTP 5xx rate < 0.1%** under the defined load, and **ingestion ≥ 50 pages/min on CPU** — containers auto-restart via health checks without data loss or duplicate side effects, and the VM SPOF mitigations (accepting host-loss RTO of 2 h as a documented risk against the 99.9% target) and relaxed local-mode targets are documented. | `NFR-AVAIL-1`, `NFR-REL-1` | Load test (Apache JMeter), chaos test (container kill) |
| **AC-M11-5** | **Given** a populated Hemou instance in both production mode (managed PostgreSQL PITR + off-host blob store) and local mode (scheduled logical dump / WAL archive + local backup target), **When** a full DR drill and restore test is executed onto a freshly provisioned host using only the documented scripts and runbooks, **Then** production recovery completes within **RPO ≤ 15 min** and **RTO ≤ 2 h**, local restore recovers all documents, blobs, and audit entries intact, and the drill record is captured as compliance evidence. | `NFR-DR-1` | DR drill, automated restore test |
| **AC-M11-6** | **Given** authenticated users with conversations, feedback, `ApprovalRequest`/`WorkflowRun` records (both non-evidential and retained-as-evidence), derived document metadata containing M2 PII-tagged personal fields (e.g. drawn/checked names) indexed in search, original files in the blob store, and M6 audit log entries, **When** (a) a user attempts to export or delete **another user's** data, (b) a user (or an `Admin`, whose action is audited) executes DSR **Export** and then **Delete** for the subject, **Then** (a) another user's request is denied (`403`), and (b) Export returns a complete subject-scoped bundle with zero other-user data; Delete removes conversations, messages, feedback, and non-evidential approvals/workflows, **pseudonymizes the actor** on retained workflow/approval evidence, **redacts** PII-tagged derived metadata and updates the search projection atomically (reflected in search results), **retains** original blob files under the documented retention policy, deletes matching `audit_payloads` with a retention tombstone, and `VerifyAuditChainCommand` reports the hash chain **valid** with tombstoned payloads marked **expired/unavailable**. | `COMP-1`, `FR-AUD-2`, `NFR-PRIV-1` | E2E & integration (Testcontainers) |
| **AC-M11-7** | **Given** an `Admin` user and a non-admin user, **When** requesting the ISO 27001 / SOC 2 access review role-membership report and inspecting the repository's compliance pack, **Then** only `Admin` can export the report (logged in the audit chain; non-admin gets `403`), and the repo contains the verified data retention policy, vulnerability management cadence, PR/release change management procedure, incident response runbook, backup/restore test records, and final `v1.0.0` portfolio deliverables (`PG-1`–`PG-8`). | `COMP-2`, `PG-1`–`PG-8` | API security test, documentation & release checklist audit |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Deploying with Development auth bypasses, permissive CORS, or default Compose passwords still active | Complete authentication bypass or secret compromise in production | `ProductionConfigStartupValidator` fails fast at startup outside Development if any dev gate, wildcard CORS, unencrypted DB link, or default secret is detected |
| Deleting rows from the `audit_entries` table during a GDPR DSR delete | Breaks the cryptographic SHA-256 hash chain and invalidates audit integrity | Follow M6 payload separation: delete only the user's records in `audit_payloads`, append a retention/tombstone event, and keep every `audit_entries` envelope and hash intact |
| Running DbUp schema migrations without a verified pre-migration backup | Irreversible forward-only schema change cannot be rolled back on failure | Gate production deployments on an automated pre-migration backup/snapshot check before DbUp executes |
| Bundling AGPL-licensed monitoring or object-storage servers (such as Grafana) in repository Compose files | Violates the repository's permissive-licenses-only policy | Bundle only permissive-licensed tools (Prometheus, Alertmanager, OTel Collector, Perses/Aspire Dashboard, SeaweedFS, Caddy/Nginx); document Grafana strictly as an optional external tool |
| Leaving local-mode backups untested or assuming a single app VM has zero downtime | Silent backup corruption or missed 2 h RTO during a host failure | Schedule automated restore verification tests and document single-VM SPOF mitigations (managed DB HA, off-host blob storage, immutable images, scripted VM re-provisioning) |
| Relying on mutable `:latest` container tags in production Compose | Non-reproducible deployments and broken rollbacks | Pin all base and service images by immutable digest; build release images tagged with `v1.0.0` |

---

## 8. Demo script and portfolio artifacts

- **Demo script (10 min):**
  1. Show the identical container images running in **fully local mode** and in **production Compose mode** behind the TLS reverse proxy connected to PostgreSQL over TLS.
  2. Trigger a startup failure test proving a forgotten Development gate is rejected in production mode.
  3. Open Prometheus + Alertmanager + Aspire Dashboard / Perses showing live SLO metrics and a firing synthetic alert rule.
  4. Execute a GDPR DSR **Export** and **Delete** for a test user, then run `VerifyAuditChainCommand` to prove the hash chain remains valid with tombstoned payloads.
  5. Export an `Admin` ISO 27001 / SOC 2 access review report and walk through the DR restore verification result and 500-user load test summary.
- **Portfolio artifacts (`PG-1`–`PG-8` final `v1.0.0` sign-off):**
  - Final polished `README.md` with full architecture diagram, live demo GIFs across M1–M11, quick start, and release notes for `v1.0.0`.
  - Complete `docs/runbooks/` set (deploy, rollback, backup/restore, DR drill, key rotation, model swap, incident response).
  - `docs/compliance/` pack (data retention policy, vulnerability cadence, change management, evidence checklist).
  - `docs/capacity-and-sizing.md` with medium-scale (500 users / 500k docs) load-test methodology, results, and VM sizing guidance.
  - Final `docs/configuration.md` and ADR index covering all milestones `M0`–`M11`.

---

## 9. Risks and open questions

- **Single application VM SPOF under 99.9% availability:** A single VM allows ~43.8 minutes/month of downtime at 99.9%, whereas a full host rebuild has a 2 h RTO. Mitigation: managed PostgreSQL handles DB HA/PITR, off-host blob storage protects files, container health checks + auto-restart handle process crashes in seconds, and scripted VM re-provisioning handles rare host loss; clearly document that zero-downtime OS patching or multi-VM HA is out of scope for `v1.0.0`.
- **Managed PostgreSQL provider differences:** Exact `pgvector` version availability and private-networking setup vary across cloud providers (Azure Database for PostgreSQL, AWS RDS, GCP Cloud SQL, Neon, etc.). Keep `DatabasePreflightChecker` and runbooks provider-neutral by validating `pgvector`, Postgres version, and TLS directly.
- **Optional vLLM GPU node:** vLLM requires a dedicated GPU host outside the CPU-only 16 GB local machine; verify the OpenAI-compatible adapter configuration against a local mock in CI and document GPU sizing as an optional production profile.

---

## 10. Effort estimate

- **Time:** ~28–36 hours (~3.5–4.5 weeks at 6–10 hours/week).
- **Expected files:** ~12–16 production/config/runbook files (deployment Compose & hardening, startup validator, DB preflight, OTel/Prometheus/Alertmanager rules, DSR export/delete, access review report) and ~10–14 test/load-test files.

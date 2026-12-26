# Hemou Milestone Specifications

Detailed, text-only implementation specifications for **Hemou** (`v0.1.0` through `v1.0.0`), aligned with:
- **Product Requirements:** [`docs/PRD.md`](../PRD.md)
- **Domain Model (DDD + Clean Architecture):** [`docs/domain-model.md`](../domain-model.md)

Every milestone spec uses a consistent 10-section structure (Target, Entry criteria & dependencies, Procedure, Domain design, Workflow, Acceptance criteria, Pitfalls & security checks, Demo script & portfolio artifacts, Risks & open questions, Effort estimate) and enforces DDD + Clean Architecture rules (`Hemou.SharedKernel`, `Hemou.Domain`, `Hemou.Application`, `Hemou.Infrastructure`, `Hemou.Api`, `Hemou.Architecture.Tests`).

---

## Milestone Index

| Milestone | Title | Release Tag | User Stories | Primary PRD IDs | ACs | Effort Estimate | Status |
| :--- | :--- | :---: | :--- | :---: | :---: | :--- | :--- |
| **[M0](M000-foundation.md)** | Foundation (As-Built Record) | `v0.1.0` | — | 2 | 6 | Completed (`00c4601`) | Done (DDD migrated in M1) |
| **[M1](M001-ingestion-core-open-file-model.md)** | Ingestion Core & Open File Model (+ DDD Refactor) | `v0.2.0` | Foundation for US-1–US-4 | 32 | 13 | 34–46 h (~4–5.5 wks) | Done |
| **[M2](M002-document-intelligence.md)** | Document Intelligence | `v0.3.0` | US-4 (foundation for US-1–US-3) | 12 | 11 | 28–36 h (~3.5–4.5 wks) | Done |
| **[M3](M003-hybrid-search-cited-answers.md)** | Hybrid Search & Cited Answers | `v0.4.0` | US-1, US-2, US-3 | 12 | 9 | 26–34 h (~3–4 wks) | Done |
| **[M4](M004-identity-authorized-tools.md)** | Identity & Authorized Tools | `v0.5.0` | Foundation for US-5 | 11 | 8 | 28–36 h (~3.5–4.5 wks) | Done |
| **[M5](M005-workflows-approvals.md)** | Workflows & Approvals | `v0.6.0` | US-5 | 5 | 6 | 24–32 h (~3–4 wks) | Done |
| **[M6](M006-audit-observability-evaluation.md)** | Audit, Observability & Evaluation | `v0.7.0` | Supports US-5 | 9 | 7 | 24–32 h (~3–4 wks) | Done |
| **[M7](M007-more-formats-hardening.md)** | More Formats, OCR & Enterprise Hardening | `v0.8.0` | US-6 | 7 | 7 | 28–36 h (~3.5–4.5 wks) | Done |
| **[M8](M008-code-knowledge-track-b.md)** | Code Knowledge (Track B) | `v0.9.0` | Foundation for US-7 | 2 | 4 | 24–32 h (~3–4 wks) | Done |
| **[M9](M009-api-contracts-query-router.md)** | API Contracts & Query Router | `v0.10.0` | Advances US-7 | 2 | 4 | 20–28 h (~2.5–3.5 wks) | Done |
| **[M10](M010-service-graph-graphrag.md)** | Service Dependency Graph & GraphRAG | `v0.11.0` | US-7 | 1 | 4 | 24–32 h (~3–4 wks) | Done |
| **[M11](M011-production-readiness.md)** | Production Readiness | `v1.0.0` | Operationalizes US-1–US-7 & PG-1–PG-8 | 7 | 7 | 28–36 h (~3.5–4.5 wks) | Done |
| **Total** | **12 milestones (M0–M11)** | `v0.1.0`–`v1.0.0` | **US-1 through US-7** | **102 / 102** | **86** | **288–380 h (M1–M11)** | **0 unassigned IDs** |

> **Post-`v1.0.0` releases:** **M12** (External AI Ingestion Providers & Egress Policy, [ADR 0016](../adr/0016-external-ai-ingestion-providers-and-egress-policy.md)) and **O1 A1** (Runtime Role Split + Postgres `LISTEN/NOTIFY` backplane + runtime OIDC config) shipped in `v1.1.0`, dependency/runtime base updates shipped in `v1.1.1`, and documentation/ERD sync shipped in `v1.1.2`. See [`CHANGELOG.md`](../../CHANGELOG.md).

---

## PRD Traceability Matrix (102 / 102 IDs)

Every PRD requirement ID is assigned to **exactly one** primary owning milestone. Later milestones that explicitly extend a requirement are listed in the final column.

### Open File Model (`FT-1` – `FT-9`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FT-1` | M1 | `AC-M1-3` | M7 (`AC-M7-1`), M8, M9 |
| `FT-2` | M1 | `AC-M1-3` | — |
| `FT-3` | M1 | `AC-M1-3` | — |
| `FT-4` | M1 | `AC-M1-7` | M2 (classifier/extractor versions), M7 (`AC-M7-1`) |
| `FT-5` | M1 | `AC-M1-4` | M7 (`AC-M7-1`), M8, M9 |
| `FT-6` | M1 | `AC-M1-4` | M7 (`AC-M7-1`), M8, M9 |
| `FT-7` | M7 | `AC-M7-2` | — |
| `FT-8` | M1 | `AC-M1-3` | M7 (`AC-M7-1`) |
| `FT-9` | M3 | `AC-M3-5` | M7 (Office/image previews) |

### Blob Storage (`BS-1` – `BS-4`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `BS-1` | M1 | `AC-M1-2` | M7 (`AC-M7-3` SeaweedFS S3-compatible verification) |
| `BS-2` | M1 | `AC-M1-2` | — |
| `BS-3` | M1 | `AC-M1-2`, `AC-M1-13` | — |
| `BS-4` | M1 | `AC-M1-9` | M4 (real Keycloak JWT ACL check) |

### Ingestion (`FR-ING-1` – `FR-ING-7`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-ING-1` | M1 | `AC-M1-5`, `AC-M1-13` | — |
| `FR-ING-2` | M1 | `AC-M1-5` | M4 (`AC-M4-3` Upload), M8 (`AC-M8-1` Git) |
| `FR-ING-3` | M1 | `AC-M1-6`, `AC-M1-13` | — |
| `FR-ING-4` | M1 | `AC-M1-5`, `AC-M1-8` | — |
| `FR-ING-5` | M1 | `AC-M1-4`, `AC-M1-5` | M7 (`AC-M7-1` `NeedsOcr` re-processing) |
| `FR-ING-6` | M1 | `AC-M1-4`, `AC-M1-8` | M2 (metadata in embedding text), M8 (symbol-enriched code chunks) |
| `FR-ING-7` | M1 | `AC-M1-4` | — |

### Document Intelligence (`FR-DI-1` – `FR-DI-9`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-DI-1` | M2 | `AC-M2-2` | — |
| `FR-DI-2` | M2 | `AC-M2-3` | M6 (`AC-M6-3` PII redaction of personal-data tagged fields) |
| `FR-DI-3` | M2 | `AC-M2-4` | — |
| `FR-DI-4` | M2 | `AC-M2-4`, `AC-M2-5` | — |
| `FR-DI-5` | M2 | `AC-M2-5` | — |
| `FR-DI-6` | M2 | `AC-M2-5` | — |
| `FR-DI-7` | M2 | `AC-M2-6`, `AC-M2-10`, `AC-M2-11` | M3 (`AC-M3-3` default current-revision retrieval) |
| `FR-DI-8` | M2 | `AC-M2-7`, `AC-M2-11` | M4 (real JWT reviewer identity) |
| `FR-DI-9` | M2 | `AC-M2-8`, `AC-M2-11` | — |

### Retrieval (`FR-RET-1` – `FR-RET-6`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-RET-1` | M3 | `AC-M3-1` | — |
| `FR-RET-2` | M3 | `AC-M3-2` | M4 (`AC-M4-2` Keycloak JWT principals) |
| `FR-RET-3` | M3 | `AC-M3-3` | — |
| `FR-RET-4` | M3 | `AC-M3-1` | M8 (`AC-M8-2` `code` profile), M9 (`AC-M9-1` `api_specs` profile) |
| `FR-RET-5` | M9 | `AC-M9-2`, `AC-M9-3`, `AC-M9-4` | M10 (`AC-M10-2` GraphRAG impact intent) |
| `FR-RET-6` | M3 | `AC-M3-4` | — |

### Chat & Grounding (`FR-CHAT-1` – `FR-CHAT-6`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-CHAT-1` | M0 | `AC-M0-2`, `AC-M0-3` | M3 (`citations`), M4 (`tool_call`), M5 (`approval_required`) |
| `FR-CHAT-2` | M3 | `AC-M3-5`, `AC-M3-10` | M8 (`AC-M8-3` code file/line/commit citations) |
| `FR-CHAT-3` | M3 | `AC-M3-6` | — |
| `FR-CHAT-4` | M3 | `AC-M3-8`, `AC-M3-10` | M4 (per-user OIDC conversation ownership) |
| `FR-CHAT-5` | M6 | `AC-M6-4` | — |
| `FR-CHAT-6` | M3 | `AC-M3-7` | M7 (`AC-M7-5` red-team prompt-injection guardrails) |

### Document Library (`FR-LIB-1` – `FR-LIB-3`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-LIB-1` | M1 | `AC-M1-10` | M2 (document type, metadata & revision filters) |
| `FR-LIB-2` | M2 | `AC-M2-9` | — |
| `FR-LIB-3` | M4 | `AC-M4-3` | — |

### Identity & Access (`FR-ID-1` – `FR-ID-4`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-ID-1` | M4 | `AC-M4-1` | — |
| `FR-ID-2` | M4 | `AC-M4-1` | — |
| `FR-ID-3` | M4 | `AC-M4-2` | — |
| `FR-ID-4` | M4 | `AC-M4-1` | — |

### Tools (`FR-TOOL-1` – `FR-TOOL-4`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-TOOL-1` | M4 | `AC-M4-4` | M5 (write tools) |
| `FR-TOOL-2` | M4 | `AC-M4-4` | M5 (write tools) |
| `FR-TOOL-3` | M4 | `AC-M4-4` | M5 (write tools) |
| `FR-TOOL-4` | M4 | `AC-M4-5` | M5 (write tools) |

### Workflows & Approvals (`FR-WF-1` – `FR-WF-5`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-WF-1` | M5 | `AC-M5-1` | — |
| `FR-WF-2` | M5 | `AC-M5-2` | — |
| `FR-WF-3` | M5 | `AC-M5-3` | — |
| `FR-WF-4` | M5 | `AC-M5-4` | — |
| `FR-WF-5` | M5 | `AC-M5-5` | — |

### Audit (`FR-AUD-1` – `FR-AUD-3`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-AUD-1` | M6 | `AC-M6-1` | M11 (`AC-M11-6`, `AC-M11-7`) |
| `FR-AUD-2` | M6 | `AC-M6-2` | M11 (`AC-M11-6` DSR payload tombstoning) |
| `FR-AUD-3` | M6 | `AC-M6-3` | M11 (`AC-M11-7`) |

### Evaluation (`FR-EVAL-1` – `FR-EVAL-3`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-EVAL-1` | M6 | `AC-M6-5` | M9 (code/API/routing questions), M10 (US-7 blast-radius questions) |
| `FR-EVAL-2` | M6 | `AC-M6-5` | M10 (US-7 blast-radius verification) |
| `FR-EVAL-3` | M6 | `AC-M6-6` | — |

### Administration (`FR-ADM-1` – `FR-ADM-3`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-ADM-1` | M7 | `AC-M7-7` | — |
| `FR-ADM-2` | M1 | `AC-M1-6`, `AC-M1-7`, `AC-M1-9` | — |
| `FR-ADM-3` | M1 | `AC-M1-1`, `AC-M1-10` | — |

### Track B — Software Engineering Knowledge (`FR-DEV-1` – `FR-DEV-4`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `FR-DEV-1` | M8 | `AC-M8-1`, `AC-M8-4` | — |
| `FR-DEV-2` | M8 | `AC-M8-2`, `AC-M8-3` | — |
| `FR-DEV-3` | M9 | `AC-M9-1`, `AC-M9-3`, `AC-M9-4` | — |
| `FR-DEV-4` | M10 | `AC-M10-1`, `AC-M10-2`, `AC-M10-3`, `AC-M10-4` | — |

### Non-Functional Requirements (`NFR-*`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `NFR-SEC-1` | M7 | `AC-M7-4` | M0 (`AC-M0-1`, `AC-M0-3`), M11 (`AC-M11-2` TLS & container hardening) |
| `NFR-SEC-2` | M7 | `AC-M7-5` | — |
| `NFR-SEC-3` | M1 | `AC-M1-1`, `AC-M1-9`, `AC-M1-11` | M11 (`AC-M11-2` secret files & rotation) |
| `NFR-PRIV-1` | M6 | `AC-M6-3` | M11 (`AC-M11-6` GDPR DSR export/delete) |
| `NFR-PERF-1` | M7 | `AC-M7-6` | M11 (`AC-M11-4` 500-user load test) |
| `NFR-REL-1` | M7 | `AC-M7-6` | M11 (`AC-M11-4` chaos/auto-restart) |
| `NFR-OBS-1` | M6 | `AC-M6-7` | M11 (`AC-M11-3` Prometheus + Alertmanager) |
| `NFR-PORT-1` | M7 | `AC-M7-3` | M11 (`AC-M11-1` prod/local image parity) |
| `NFR-CFG-1` | M1 | `AC-M1-1`, `AC-M1-11` | M0 (`AC-M0-1`, `AC-M0-4`), M11 (`AC-M11-2`) |
| `NFR-A11Y-1` | M3 | `AC-M3-9` | — |
| `NFR-I18N-1` | M3 | `AC-M3-9` | — |
| `NFR-MAINT-1` | M0 | `AC-M0-5` | M1–M11 (`Hemou.Architecture.Tests` in every milestone) |

### Production Readiness & Compliance (`PRD-OPS-*`, `NFR-AVAIL-*`, `NFR-DR-*`, `COMP-*`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `PRD-OPS-1` | M11 | `AC-M11-1` | — |
| `PRD-OPS-2` | M11 | `AC-M11-2` | — |
| `PRD-OPS-3` | M11 | `AC-M11-3` | — |
| `NFR-AVAIL-1` | M11 | `AC-M11-4` | — |
| `NFR-DR-1` | M11 | `AC-M11-5` | — |
| `COMP-1` | M11 | `AC-M11-6` | — |
| `COMP-2` | M11 | `AC-M11-7` | — |

### Portfolio & Quality Gates (`PG-1` – `PG-8`, `QA-1` – `QA-5`)

| PRD ID | Primary Owner | Primary AC IDs | Extended By (AC IDs) |
| :--- | :---: | :--- | :--- |
| `PG-1` | M1 | `AC-M1-11` | M11 (`AC-M11-7` final `v1.0.0` release sign-off) |
| `PG-2` | M1 | `AC-M1-11` | M2–M11 (ADRs & final `v1.0.0` sign-off in `AC-M11-7`) |
| `PG-3` | M2 | `AC-M2-1` | M8–M11 (`AC-M11-7` final `v1.0.0` sign-off) |
| `PG-4` | M1 | `AC-M1-11` | M6 (`AC-M6-5`), M11 (`AC-M11-7` final `v1.0.0` sign-off) |
| `PG-5` | M1 | `AC-M1-11` | M0 (`AC-M0-6` Partial; `v0.1.0`), M11 (`AC-M11-7` `v1.0.0`) |
| `PG-6` | M1 | `AC-M1-11` | M2–M11 (`AC-M11-7` final `v1.0.0` sign-off) |
| `PG-7` | M1 | `AC-M1-11` | M2–M11 (`AC-M11-7` final `v1.0.0` sign-off) |
| `PG-8` | M4 | `AC-M4-6` | M5–M11 (`AC-M11-7` final `v1.0.0` sign-off) |
| `QA-1` | M1 | `AC-M1-10` | M2–M10 (Playwright e2e grows per milestone) |
| `QA-2` | M4 | `AC-M4-2` | M5 (`AC-M5-3`, `AC-M5-4`, `AC-M5-6`), M7, M8 (`AC-M8-4`), M9 (`AC-M9-3`), M10 (`AC-M10-3`) |
| `QA-3` | M2 | `AC-M2-1` | — |
| `QA-4` | M1 | `AC-M1-11` | M6 (`AC-M6-5` CI eval smoke test) |
| `QA-5` | M1 | `AC-M1-11` | M0 (`AC-M0-6` Partial; first PR workflow in M1) |

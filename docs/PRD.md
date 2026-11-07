# Hemou: Product Requirements Document (PRD) v1.0

> **For the implementing AI agent:** read this whole document before writing any code. It's the master specification for the Hemou application. Build it **one milestone at a time** (section 4), with each milestone on its own branch and pull request. When a milestone-specific prompt is supplied, follow it as the detailed spec for that milestone. Where it conflicts with this PRD, the milestone prompt wins for that milestone only. This document contains requirements, not source code.

---

## 1. Product vision

### 1.1 Problem
Engineering organizations (EPC contractors, manufacturers, utilities, plant operators) keep their knowledge in thousands of files: drawings, technical specifications, material and test certificates, datasheets, manuals, reports, and correspondence. Engineers lose hours a week searching for that material. They act on superseded revisions without realizing it, and they can't trace where an answer came from. Actions on internal systems, such as raising change requests or updating work orders, are manual and easy to get wrong.

### 1.2 Product
**Hemou** is a self-hostable enterprise AI assistant for engineering knowledge. It:
1. **Ingests any file type.** It stores everything, extracts text and structure where it can, and adds new formats later without re-uploading.
2. **Understands document types.** It recognizes drawings, specifications and certificates, and reads title blocks, headers and certificate fields into searchable metadata.
3. **Answers with proof.** Hybrid search plus reranking produces grounded answers with exact citations: document, revision, section, page and region.
4. **Acts safely.** It calls internal APIs as the signed-in user, never with a privileged service account. Every write action waits for human approval.
5. **Is accountable.** It keeps a tamper-evident audit trail, measures answer quality, and exposes full observability.
6. **Extends to software knowledge (Track B).** It indexes Git repositories, API specs and service dependency graphs.

### 1.3 Personas
| Persona | Needs |
| :--- | :--- |
| **Engineer** | Fast, cited answers; current revisions only; find drawings and specs by number, system or tag |
| **Document controller** | Ingest sources, check extracted metadata, fix low-confidence fields, manage revisions |
| **QA/QC inspector** | Find certificates by heat number or material grade; get warnings about expired certificates |
| **Approver / manager** | Review and approve or reject proposed actions, with a clear before/after diff |
| **Administrator** | Configure sources, file formats, document types, templates, models and access rules |
| **Developer (Track B)** | Understand code, APIs and service dependencies across repositories |

### 1.4 Example user stories (each one must be demoable)
- US-1: "What is the current revision of drawing 1234-ME-DWG-001, and what changed in it?"
- US-2: "Which material certificates expire in the next 30 days?"
- US-3: "What does the piping specification require for weld inspection?" (answer cites the clause number)
- US-4: "Show all drawings for pump skid P-101" (filtered list in the document library)
- US-5: "Raise a change request for spec SP-200 section 4.2." The assistant drafts it, an approver approves, the request is created, and the action is audited.
- US-6: An administrator adds a new file format or document type through configuration, then re-processes the existing files.
- US-7 (Track B): "Which services consume the OrderPlaced event, and what breaks if its schema changes?"

### 1.5 Success metrics (measured by the evaluation suite)
| Metric | Target |
| :--- | :--- |
| Answer faithfulness (grounded in cited chunks) | ≥ 0.85 |
| Citation precision | ≥ 0.90 |
| Retrieval recall@10 on the golden set | ≥ 0.85 |
| Title block field accuracy on known templates | ≥ 95% |
| Results from chunks the user can't access (security tests) | **0** |
| Time to first token, p95 (local CPU / GPU) | < 8 s / < 3 s |
| Re-ingesting unchanged files | 0 embedding calls |

### 1.6 Non-goals for v1
Multi-tenant SaaS billing, mobile apps, real-time co-editing, CAD rendering or editing, and training or fine-tuning models.

---

## 2. Portfolio and GitHub goals
The repository `AhmedAbdElbary/Hemou` must work as a **professional portfolio project**:
- PG-1: The README must contain:
  - a one-line pitch and badges (CI, license, .NET, Angular);
  - an animated GIF or screenshots of the main flows;
  - an architecture diagram (Mermaid);
  - a feature list;
  - a quick start that works in **3 commands or fewer** (`docker compose up` plus a model pull);
  - the tech stack;
  - a roadmap;
  - links to the docs.
- PG-2: A `docs/` folder holding architecture, ADRs (architecture decision records), the security model, an evaluation report, and a configuration reference.
- PG-3: Demo data must be **synthetic and license-safe**: generated drawings, specifications and certificates (sample PDFs created by a script), plus Markdown docs. Never commit real company documents.
- PG-4: GitHub Actions CI runs build, tests, lint, the frontend build, the security scan, and the evaluation smoke test on every pull request.
- PG-5: Conventional commit messages, a CHANGELOG, semantic version tags (`v0.1.0`, and so on), and a GitHub Release for each milestone.
- PG-6: Issue and PR templates, a CONTRIBUTING guide, a SECURITY policy, a CODE_OF_CONDUCT, and the existing license.
- PG-7: No secrets in the repository or its history. Secret scanning and Dependabot are enabled.
- PG-8: A one-command demo mode that seeds the demo users, the demo corpus and the mock internal API.

---

## 3. Architecture and technology constraints
| Area | Constraint |
| :--- | :--- |
| Backend | .NET 10, ASP.NET Core Minimal APIs, SSE streaming, background workers |
| AI abstraction | `Microsoft.Extensions.AI` (`IChatClient`, `IEmbeddingGenerator`); agents and workflows use Microsoft Agent Framework. Providers can be swapped through configuration. |
| Models | Local Ollama by default (chat `llama3.2:3b`, embeddings `qwen3-embedding:0.6b`, 1024 dimensions). Optional providers: OpenAI, Azure OpenAI, GitHub Copilot SDK (chat only). |
| Storage | PostgreSQL 17 + pgvector (vectors), Postgres full-text search, and JSONB metadata. Original files live in a **blob store** (section 5.3). |
| Identity | OpenID Connect / JWT. Keycloak in Docker Compose for local and demo use. |
| Frontend | Modern Angular (standalone components, signals), streaming chat UI, document library, admin and approval screens |
| Observability | OpenTelemetry (traces, metrics, logs), with the .NET Aspire Dashboard locally |
| Packaging | Docker Compose for the full stack; every service is configured through environment variables |
| Architecture style | DDD + Clean Architecture modular monolith with bounded contexts: Knowledge, Retrieval, Conversation, Workflow, Audit, Identity & Access, Evaluation, and Track B Software Knowledge (plus minimal Shared Kernel) |
| Later options | Qdrant (vector store at scale), Apache AGE (graph queries), OCR container, vision models |

The **current state** is Phase 0, on `develop`. It has the .NET API with SSE chat and a health check, config validation, ProblemDetails error handling, the Angular chat shell, and Docker with Postgres and Ollama.

---

## 4. Milestones
| # | Milestone | Main deliverables | Release |
| :---: | :--- | :--- | :---: |
| M0 | Foundation ✅ | API, SSE chat, config, Docker, Angular shell | v0.1.0 |
| M1 | Ingestion core and open file model | Blob store, format registry, Markdown/PDF/text parsers, structure-aware chunking, jobs, document library (read-only) | v0.2.0 |
| M2 | Document intelligence | Document type registry, classifier, title block / header / certificate extraction, revision grouping, review queue | v0.3.0 |
| M3 | Hybrid search and cited answers | Vector + keyword search with RRF fusion, reranking, ACL pre-filtering, metadata filters, citations UI with source preview | v0.4.0 |
| M4 | Identity and authorized tools | Keycloak, RBAC, user JWT pass-through, mock internal API, read-only tools | v0.5.0 |
| M5 | Workflows and approvals | Multi-step agent workflows, approval cards, idempotent write actions | v0.6.0 |
| M6 | Audit, observability and evaluation | Hash-chained audit log, OpenTelemetry, evaluation harness in CI, quality dashboard | v0.7.0 |
| M7 | More formats and hardening | DOCX, XLSX/CSV, HTML, EML parsers; optional OCR; guardrails; caching; rate limits; provider swap | v0.8.0 |
| M8 | Code knowledge (Track B) | Git connector, code chunking by syntax tree (AST), `code` index profile | v0.9.0 |
| M9 | API contracts and query router | OpenAPI / AsyncAPI / proto connector, routing questions across indexes | v0.10.0 |
| M10 | Service graph (GraphRAG) | Service dependency graph, GraphRAG retrieval, impact explorer | v0.11.0 |
| M11 | Production readiness | Production single-VM Compose + managed Postgres deployment, local-mode parity, TLS, SLOs/alerting, backups/DR, GDPR DSRs, ISO 27001/SOC 2 controls, load testing, final `v1.0.0` release sign-off | v1.0.0 |

---

## 5. Open file-type model (core requirement)

**Principle: accept and store anything safely, process what we can, and re-process later.** No file is lost because its format isn't supported yet.

### 5.1 Processing levels
| Level | Name | What exists | Searchable by |
| :---: | :--- | :--- | :--- |
| L0 | **Stored** | Original bytes in the blob store; file name, size, SHA-256 hash, detected MIME type, source, timestamps | File name, file metadata, ACL |
| L1 | **Text** | Extracted plain text | + keyword and semantic search |
| L2 | **Structured** | Blocks with locators (page, section, line, sheet/cell, region) and structure-aware chunks | + exact citations |
| L3 | **Typed** | Document type + validated metadata fields with confidence scores | + metadata filters (drawing number, revision, expiry, …) |
| L4 | **Specialized** | Type-specific knowledge (code symbols, API operations, graph edges) | + code, API and graph queries |

Every document records its current level, the parser and extractor versions used, and any warnings.

### 5.2 Requirements
- FT-1 **Format registry (configuration).** Maps file signatures, MIME types and extensions to a parser, an enabled flag and limits (max size, max pages or sheets). Adding or enabling a format is a configuration change, plus the parser plugin if it's new.
- FT-2 **Content sniffing.** Detect the real type from magic bytes. Never trust the extension alone. Record mismatches as warnings.
- FT-3 **Unsupported types are kept.** Unknown or disabled formats are stored at L0 with status `Unsupported`. They appear in the library and are searchable by name and metadata.
- FT-4 **Re-processing.** An administrator can re-process documents by source, format, document type, status, or parser version. Hemou re-processes from the blob store and doesn't need to re-fetch from the source. When a parser's version changes, affected documents are flagged as outdated.
- FT-5 **Parser plugin contract.** Parsers implement one interface, declare the formats they support and their version, and output `ParsedDocument` (blocks, locators, attributes, warnings, and optional page layout with word bounding boxes). Parsers are pure. They never call the network or execute file content.
- FT-6 **Supported formats by milestone:**
  - M1: PDF, Markdown, plain text.
  - M7: DOCX, XLSX/CSV, HTML, EML/MSG; image metadata (OCR optional).
  - M8–M9: source code, OpenAPI/AsyncAPI/proto.
  - Later: DXF/DWG metadata only.
- FT-7 **Archives** (ZIP, optional, M7) expand into child documents linked to the parent, with limits on depth, file count, total uncompressed size and compression ratio to stop zip bombs.
- FT-8 **Safety.** Files are never executed. Macros and embedded scripts are ignored. A configurable list of denied types (for example executables) is stored at L0 only, or rejected. Parsing runs with time and memory limits.
- FT-9 **Previews.** The UI can show the original file (PDF viewer, Markdown rendered safely, images) or the extracted text for other formats, and download the original if the user's ACL allows.

### 5.3 Blob store
- BS-1: Files are stored by content address (SHA-256). Identical files are stored once.
- BS-2: Two providers, selected through configuration: local file system (default) and S3-compatible storage (SeaweedFS [Apache-2.0] in Docker Compose as an option).
- BS-3: Originals are kept until every document that references them is deleted (reference counting or a garbage-collection job).
- BS-4: Downloads are streamed through the API with an ACL check. The store is never reachable directly from clients.

---

## 6. Functional requirements

### 6.1 Sources and ingestion (FR-ING)
- FR-ING-1: Sources are defined in configuration or admin settings: name, connector type, location, index profile, default allowed principals (required, deny by default), include/exclude patterns, and schedule.
- FR-ING-2: Connectors implement `IKnowledgeSourceConnector`. M1 has a local-folder connector and **upload** (admin and authorized users, after M4). Later: Git, SharePoint/OneDrive, S3, web pages.
- FR-ING-3: Ingestion runs as a durable job: queued in Postgres, claimed by workers with `SKIP LOCKED`, resumed after a crash, and tracked with progress counters.
- FR-ING-4: Incremental: unchanged hash + model + profile is skipped; changed files are re-indexed atomically; files deleted at the source are removed; ACL-only changes are applied without re-embedding.
- FR-ING-5: Each document's status is one of: Pending, Stored, Processing, Indexed, NeedsOcr, NeedsReview, Unsupported, Failed. Errors are safe, readable messages.
- FR-ING-6: Chunking is structure-aware: per section, page, clause or table, with token budgets and overlap. The embedding text includes the title, section path and key metadata. Embeddings are computed in batches, and vector dimensions are checked.
- FR-ING-7: Text is sanitized: control characters removed, Unicode normalized, whitespace collapsed.

### 6.2 Document intelligence (FR-DI)
- FR-DI-1 **Document type registry (data, not code).** Each type has a name, classifier rules, a field schema (field name, data type, required, validator, normalizer), extraction templates, a chunking strategy, and display settings. Types for v1: Drawing, TechnicalSpecification, Certificate, Generic. Datasheet, Manual, Report and Correspondence can be added through configuration.
- FR-DI-2 **Classification pipeline**, cheapest first:
  1. config rules (path or file-name pattern);
  2. feature scoring (page size, orientation, text density, keywords, title block labels);
  3. LLM fallback with strict JSON output.

  Store the type, the confidence, and the method used. Results below the confidence threshold go to the review queue.
- FR-DI-3 **Metadata extraction**, layered:
  1. zone templates (known title block layouts, identified by a signature);
  2. label → value matching by position, using synonym lists;
  3. validators (revision, date, scale, "sheet x of y", certificate number formats);
  4. LLM fallback over the region text only.

  An LLM value is accepted **only if it appears word-for-word in that region text**. Each field stores value, normalized value, confidence, method, page and bounding box.
- FR-DI-4 **Drawings:** drawing number, title, revision, sheet / sheet count, scale, paper size, date, project, client, drawn/checked/approved, revision history table, notes, and bill of materials (when present). Each drawing gets a "drawing card" chunk.
- FR-DI-5 **Specifications:** document number, title, revision, issue date, project and discipline, read from repeated headers and footers. One chunk per numbered clause (for example 3.2.1), with the clause path as the locator.
- FR-DI-6 **Certificates:** certificate number, type (for example EN 10204 3.1), issuer, standard, material grade, heat/lot number, issue date and expiry date.
- FR-DI-7 **Revision management.** Documents with the same identity key (for example drawing number + sheet) are grouped. The highest valid revision is marked **current**. Search defaults to current revisions, and a toggle includes superseded ones.
- FR-DI-8 **Review queue.** A document controller reviews low-confidence classifications or fields. They see the extracted value next to a highlighted region of the source page, then accept, correct or reject. Corrections are versioned and audited. A field corrected by a person is never overwritten by a re-process.
- FR-DI-9 Metadata extracted from content must **never** change access control.

### 6.3 Retrieval (FR-RET)
- FR-RET-1: Hybrid search: vector search (HNSW) and keyword search (Postgres full-text search), fused with Reciprocal Rank Fusion (RRF), then a cross-encoder reranker (local ONNX model).
- FR-RET-2: **ACL pre-filtering in SQL**, before ranking. Results are never filtered after ranking.
- FR-RET-3: Metadata filters: document type, source, revision status, and type-specific fields (for example expiry before a date).
- FR-RET-4: Index profiles (`docs`, later `code`, `api_specs`) carry their own model, dimensions, chunking settings and ranking weights.
- FR-RET-5: A query router (`IQueryRouter`) chooses profiles and filters. It passes everything to `docs` until M9.
- FR-RET-6: Structured questions ("which certificates expire in 30 days") are answered from the metadata by a safe, parameterized query tool. The LLM never writes raw SQL.

### 6.4 Chat and citations (FR-CHAT)
- FR-CHAT-1: Streaming answers over SSE, with typed events: `delta`, `citation`, `tool_call`, `approval_required`, `done`, `error`.
- FR-CHAT-2: Every factual claim cites its sources: document title, document number, revision, section/clause, page and region. Clicking a citation opens a preview at that location.
- FR-CHAT-3: When no relevant source is found, the assistant says it doesn't know. It never answers from the model's general knowledge without saying so.
- FR-CHAT-4: Conversations are saved per user, with a history list, rename and delete.
- FR-CHAT-5: Users can rate answers (thumbs up or down plus an optional comment). The feedback feeds the evaluation dataset.
- FR-CHAT-6: Retrieved content is treated as untrusted. It's wrapped in clear delimiters, and instructions found inside documents are ignored.

### 6.5 Document library (FR-LIB)
- FR-LIB-1: Browse, search and filter documents by source, type, status, level, revision status, and metadata fields. Results are paged and sortable.
- FR-LIB-2: Document detail page: preview, metadata with confidence badges, revision history, chunks (for administrators), processing history, and download.
- FR-LIB-3: Upload (when authorized) with type detection feedback and progress.

### 6.6 Identity and access (FR-ID)
- FR-ID-1: OIDC sign-in (Keycloak locally). The API validates JWTs: issuer, audience, signing keys and lifetime.
- FR-ID-2: Roles: Reader, Engineer, DocumentController, Approver, Admin. Principals for ACLs are users, groups and roles.
- FR-ID-3: Document ACLs come from source configuration, folder rules or admin overrides. They are applied to every chunk.
- FR-ID-4: Demo realm with users for each role is seeded in demo mode.

### 6.7 Tools and integrations (FR-TOOL)
- FR-TOOL-1: A **mock internal API** service ships in the repository (for example assets, work orders, change requests). It enforces its own JWT scopes.
- FR-TOOL-2: Tools are registered with a name, description, JSON schema, a classification (read or write), and required scopes.
- FR-TOOL-3: Tools call internal APIs **with the user's token**, using pass-through or on-behalf-of exchange. Never a privileged service token.
- FR-TOOL-4: Tool arguments are validated against the schema. Calls are rate-limited, given timeouts, and audited. Tool output is treated as untrusted data.

### 6.8 Workflows and approvals (FR-WF)
- FR-WF-1: Multi-step workflows use Microsoft Agent Framework, with saved state so they can be paused and resumed.
- FR-WF-2: Every **write** tool call pauses at an approval gate. The approval card shows the action, the target, the before/after diff, and the requester.
- FR-WF-3: Approvers can approve, edit and approve, or reject. Approvals expire. They're executed exactly once, using an idempotency key.
- FR-WF-4: Separation of duties is configurable (the requester can't approve their own action).
- FR-WF-5: Approval status updates reach the UI in real time (SSE or SignalR).

### 6.9 Audit (FR-AUD)
- FR-AUD-1: The audit log is append-only and hash-chained. It records: chat questions (as a reference), retrieved chunk ids, answers, tool calls (arguments redacted where needed), approvals, admin changes, and metadata corrections.
- FR-AUD-2: An audit viewer, with filters and export, is available to administrators. A chain-verification endpoint detects tampering.
- FR-AUD-3: Retention and redaction policies are set in configuration.

### 6.10 Evaluation and quality (FR-EVAL)
- FR-EVAL-1: A golden dataset of questions, expected sources and expected facts, built over the synthetic corpus.
- FR-EVAL-2: Metrics: faithfulness, answer relevance, context recall and precision, citation precision, metadata field accuracy, latency and token cost.
- FR-EVAL-3: The evaluation runs from the CLI and in CI (a smoke subset). A full report is published to `docs/evaluation.md`, and a drop below threshold fails CI.

### 6.11 Administration (FR-ADM)
- FR-ADM-1: Screens to manage sources, the format registry, document types and field schemas, title block templates, index profiles, AI providers and models, and system settings. Changes are validated and audited.
- FR-ADM-2: Ingestion jobs dashboard: status, counts, failures, and re-process actions.
- FR-ADM-3: System health: database, vector extension, AI provider, blob store, workers, and queue depth.

### 6.12 Code and software knowledge (FR-DEV, Track B)
- FR-DEV-1: Git connector: clone or fetch, incremental sync by commit diff, and repository ACL mapping.
- FR-DEV-2: Code is chunked by syntax tree (types, methods, signatures), with citations like `repo/path:L10-L42@commit`.
- FR-DEV-3: OpenAPI / AsyncAPI / proto ingestion into endpoints, events, schemas and auth requirements.
- FR-DEV-4: A service dependency graph (HTTP, gRPC, messaging, databases) stored in Postgres (recursive queries) or Apache AGE. GraphRAG retrieval and a blast-radius view.

---

## 7. Non-functional requirements
| ID | Area | Requirement |
| :--- | :--- | :--- |
| NFR-SEC-1 | Security | OWASP ASVS L2 as the baseline. Input limits on every endpoint. ProblemDetails errors with no internal details. Strict CORS. Security headers. |
| NFR-SEC-2 | AI security | Defences against prompt injection (delimiters, untrusted-content policy, tool allow-list, approvals for writes). Output is rendered as text or sanitized Markdown, never raw HTML. |
| NFR-SEC-3 | Secrets | User secrets or env vars locally, a key vault in production. Secret scanning in CI. |
| NFR-PRIV-1 | Privacy | Personal data fields (names, signatures on certificates) are tagged. Redaction is configurable in answers and logs. Document content is never logged. |
| NFR-PERF-1 | Performance | Search p95 < 500 ms for 100k chunks (excluding the LLM). Ingestion ≥ 50 pages/min on CPU (excluding OCR). |
| NFR-REL-1 | Reliability | Idempotent jobs and actions. Retries with backoff. Circuit breakers on AI providers. Graceful degradation (keyword-only search if embeddings are unavailable). |
| NFR-OBS-1 | Observability | OpenTelemetry traces across HTTP → retrieval → LLM → tools. GenAI metrics: tokens, latency, model. Structured logs with correlation ids. |
| NFR-CFG-1 | Configuration | No hardcoded settings. Typed options are validated at startup. Every setting is documented in `docs/configuration.md`. |
| NFR-PORT-1 | Portability | Runs fully offline on one 16 GB machine using local models. The same images work with hosted models through configuration only. |
| NFR-A11Y-1 | Accessibility | WCAG 2.1 AA for the main flows. Keyboard navigation. ARIA live region for streamed answers. |
| NFR-I18N-1 | Internationalization | English UI and English full-text search in v1. UI strings are kept outside the code so more languages can be added later. |
| NFR-MAINT-1 | Maintainability | Bounded-context structure, one type per file, ADRs for key decisions, and the test coverage described in section 10. |
| PRD-OPS-1 | Deployment & hosting parity | Production mode runs one application VM with Docker Compose (API, web, workers, TLS reverse proxy, Ollama or hosted provider) + managed PostgreSQL (with `pgvector`, compatible version, private networking, TLS). Fully local mode remains first-class from the same container images via configuration and Compose profiles only. Model hosting is configurable (self-hosted Ollama, optional vLLM on a GPU node, or hosted providers). |
| PRD-OPS-2 | Production hardening & TLS | TLS everywhere (reverse proxy with automatic or provided certificates). Production secrets via env/secret files with documented rotation (no vault product required). Hardened containers (non-root, read-only root filesystem where possible, pinned image digests) and an enforced production configuration checklist disabling all dev gates. |
| PRD-OPS-3 | SLOs, alerting & runbooks | OpenTelemetry exported to permissive-licensed tooling: Prometheus + Alertmanager (Apache-2.0) with Aspire Dashboard or Perses (Apache-2.0); Grafana is optional/external and never bundled. Alert rules cover availability, latency, error rate, queue depth, ingestion failures, certificate expiry, and backup failures. Includes operational runbooks (deploy, rollback, backup/restore, DR drill, key rotation, model swap, incident), release procedure, and forward-only DbUp migration safety (backup before migrating). |
| NFR-AVAIL-1 | Availability & scale | Production target: 99.9% availability at medium scale (up to 500 users, ~500k documents) with documented capacity assumptions, load tests, and VM sizing guidance. Managed PostgreSQL provides HA; app VM single-point-of-failure mitigations (health checks, auto-restart, immutable images, scripted re-provisioning within RTO, off-host/replicated blob storage) are documented and verified. Local mode documents relaxed targets. |
| NFR-DR-1 | Backup & disaster recovery | Production targets: RPO ≤ 15 min (managed PostgreSQL PITR) and RTO ≤ 2 h (scripted VM re-provisioning + verified restore). Local mode provides scheduled logical dumps and/or WAL archiving to a local or off-host target with a tested restore runbook. |
| COMP-1 | GDPR data subject requests | Export and delete a user's conversations, feedback, and personal data fields. Reconciled with the M6 immutable hash-chained audit log via payload separation: delete the payload, append a retention/tombstone event, and keep the audit chain valid. |
| COMP-2 | ISO 27001 / SOC 2 controls | Access reviews (role membership reports), change management via PRs and tagged releases, evidence collection (CI logs, release notes, audit exports), vulnerability management cadence, backup/restore test records, incident response runbook, and a documented data retention policy. |

---

## 8. Data model overview (entities, not SQL)
Source · IngestionJob · Blob · Document (level, status, type, metadata, revision group, current flag, parser versions, ACL) · DocumentVersion/Revision group · Chunk (content, locator, embedding, ACL, profile) · FormatDefinition · DocumentTypeDefinition (field schema, rules) · TitleBlockTemplate · ExtractedField (value, confidence, method, bbox, corrected-by) · ReviewItem · Conversation · Message · Citation · Feedback · ToolDefinition · WorkflowRun · ApprovalRequest · AuditEntry · EvalRun · EvalResult · (Track B) Repository · CodeSymbol · ApiOperation · ServiceNode · ServiceEdge.

### Domain model
The authoritative DDD bounded-context map, ubiquitous language glossary, aggregate boundaries, invariants, domain events, commands/queries, repositories, and integration events are defined in [docs/domain-model.md](domain-model.md).

---

## 9. API surface (endpoint groups)
`/api/health/*` · `/api/chat/*` (stream, conversations, feedback) · `/api/knowledge/documents/*` (list, detail, preview, download, chunks, reprocess) · `/api/ingestion/*` (jobs, uploads) · `/api/review/*` · `/api/workflows/*` and `/api/approvals/*` · `/api/audit/*` · `/api/admin/*` (sources, formats, document types, templates, profiles, providers) · `/api/eval/*`. Every endpoint needs authentication after M4 (except health checks), uses role-based policies, and returns ProblemDetails errors. An OpenAPI document is generated and published.

---

## 10. Quality and delivery
- QA-1: Unit tests for parsers, chunkers, extractors, validators and domain rules. Integration tests run against Postgres with pgvector (Testcontainers). API tests. Angular unit tests. One end-to-end smoke test (Playwright) for each main user story.
- QA-2: **Security tests:** a user without access never receives a restricted chunk, citation or metadata value. A write tool never runs without approval.
- QA-3: Synthetic corpus generator: drawings with title blocks (at least 2 templates), specifications with headers/footers and numbered clauses, certificates, Markdown docs, and some unsupported files, each with known expected metadata.
- QA-4: CI pipeline: restore, build (warnings treated as errors), tests, frontend lint/test/build, dependency and secret scans, the evaluation smoke test, and a Docker image build.
- QA-5: Each milestone ends with a pull request to `develop`, a review, a release tag and release notes. `master` holds released versions only.

---

## 11. Engineering rules (apply to every change)
1. Keep changes small and reviewable. State the scope before editing, with planned files and exclusions. Changes over 5 production files or 200 lines need to be flagged in the PR.
2. One class, record, enum or interface per `.cs` file. New private static methods go after the public methods. Never reorder existing members.
3. No hardcoded settings. Use options with validation and `ValidateOnStart`.
4. Dependencies point inward only: `Api` -> `Application` -> `Domain`; `Infrastructure` -> `Application`/`Domain`. `Domain` has no framework or vendor SDK references. Vendor code lives in `Hemou.Infrastructure`.
5. Aggregates are changed only through their own methods; invariants are enforced inside the aggregate. Every aggregate root is loaded and saved only through its repository.
6. Contexts talk only through application contracts or integration events, never through another context's domain or tables. Architecture tests enforce layer direction and bounded-context isolation.
7. Never log document content or tokens. Never expose internal URLs or exception text to clients.
8. Treat document content and tool output as untrusted. Never execute file content.
9. Commits use conventional commit messages, with no AI co-author trailers. Nothing is pushed without approval.
10. Update `docs/` and the README in the same pull request as the behaviour change.

---

## 12. Definition of done (per milestone)
- All acceptance criteria for the milestone pass, and their tests exist.
- Build has 0 warnings, all tests are green, and CI is green.
- Docs updated: README, configuration reference, and an ADR for each new decision.
- Demo: the milestone's user stories can be shown end to end with the synthetic corpus. Screenshots or a GIF are updated.
- Security checks for the milestone are reviewed (ACL leaks, injection, secrets).
- Merged into `develop` through a pull request, tagged, and released with notes.

---

## 13. Assumptions and open questions
- A1: Most PDFs are digital (text can be selected). OCR is optional, from M7.
- A2: A few known title block templates exist. More are added through configuration.
- A3: English only for v1.
- A4: The local LLM may be used as a fallback for classification and extraction, under the grounding rule in FR-DI-3.
- Q1: Which real external systems should tools target after the mock API (for example Jira, SAP PM, Maximo)? *(Recommended default, pending user confirmation: mock API only for v1; external connectors deferred.)*
- Q2: Which cloud SharePoint or file-share connectors matter first? *(Recommended default, pending user confirmation: local folder + Git only for v1; SharePoint and cloud file-share connectors deferred.)*
- Q3: Should certificate expiry trigger notifications (email or Teams) in v1? *(Recommended default, pending user confirmation: no expiry notifications in v1; expiry queries only.)*

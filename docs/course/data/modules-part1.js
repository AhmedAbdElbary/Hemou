window.HEMOU_COURSE = window.HEMOU_COURSE || {};

window.HEMOU_COURSE.modulesPart1 = [
  {
    id: "m00",
    code: "M-00",
    milestone: "M0",
    release: "v0.1.0",
    title: "Course Orientation & M0 Foundation",
    subtitle: "The engineering knowledge problem, six personas, US-1..US-7, PRD §1.5 targets, v0.1.0–v1.1.2 roadmap, and the M0 vertical slice",
    objectives: [
      "Articulate the enterprise engineering knowledge problem and how Hemou's 6 personas and 7 demoable user stories (US-1..US-7) solve it.",
      "Distinguish explicit v1 scope from v1 non-goals and verify the measurable PRD §1.5 quality, security, and latency targets.",
      "Trace the milestone release timeline from M0 (v0.1.0) through M11 (v1.0.0), M12 + O1 A1 (v1.1.0), and v1.1.1–v1.1.2.",
      "Explain the M0 vertical slice (Hemou.Core, SSE chat, Ollama llama3.2:3b & qwen3-embedding:0.6b, PostgreSQL 17 + pgvector) and the 4.8 GB CPU Docker envelope vs production sizing targets."
    ],
    diagramIds: [],
    screenshots: [
      {
        src: "../screenshots/chat.png",
        caption: "Hemou Angular 21 streaming chat shell (POST /api/chat/stream over SSE with grounded citations and scope controls)"
      }
    ],
    decisionIds: ["ADR-0001", "X-02", "X-07", "X-10"],
    sections: [
      {
        heading: "1. The Engineering Knowledge Problem & Product Vision",
        bodyHtml: `
<p>Engineering organizations—EPC contractors, manufacturers, utilities, and plant operators—accumulate operational truth across thousands of heterogeneous files: CAD-exported PDF drawings, technical specifications, material and test certificates (e.g., EN 10204 3.1), datasheets, manuals, reports, and correspondence. Without a dedicated knowledge system, engineers lose hours hunting across shared drives, act on superseded revisions without realizing it, cannot trace which clause or title-block region backed an answer, and perform error-prone manual updates against internal enterprise systems.</p>
<p><strong>Hemou</strong> is a self-hostable enterprise AI assistant built around six core capabilities:</p>
<ol>
  <li><strong>Ingests any file type safely:</strong> stores original bytes in a content-addressed blob store, extracts text and layout where possible, and re-processes L0 files later when new formats are enabled.</li>
  <li><strong>Understands document types:</strong> classifies drawings, specifications, and certificates and extracts validated metadata with bounding boxes and confidence scores.</li>
  <li><strong>Answers with verifiable proof:</strong> combines ACL-pre-filtered hybrid search and cross-encoder reranking to emit exact citations (document, revision, clause/section, page, and region).</li>
  <li><strong>Acts safely on internal systems:</strong> executes tools strictly under the signed-in user's delegated JWT (never a privileged service account) and gates every write behind human approval.</li>
  <li><strong>Remains accountable:</strong> enforces an append-only, hash-chained audit trail, CI-gated evaluation metrics, and OpenTelemetry observability.</li>
  <li><strong>Extends to Track B software knowledge:</strong> indexes Git repositories (AST symbols), OpenAPI/AsyncAPI/Protobuf contracts, and a PostgreSQL service dependency graph for blast-radius GraphRAG.</li>
</ol>
<blockquote><strong>v1 Explicit Non-Goals (docs/PRD.md §1.6):</strong> Multi-tenant SaaS billing, mobile apps, real-time co-editing, CAD rendering or editing, and training or fine-tuning models.</blockquote>
        `,
        codeRefs: ["docs/PRD.md"]
      },
      {
        heading: "2. Six Personas & Seven Demoable User Stories (US-1..US-7)",
        bodyHtml: `
<p>Every feature in Hemou maps to six concrete personas and seven end-to-end demoable user stories defined in <code>docs/PRD.md</code> §1.3–§1.4:</p>
<table>
  <thead>
    <tr><th>Persona</th><th>Primary Needs</th></tr>
  </thead>
  <tbody>
    <tr><td><strong>Engineer</strong></td><td>Fast, cited answers restricted to current revisions; locate drawings and specs by number, system, or equipment tag.</td></tr>
    <tr><td><strong>Document controller</strong></td><td>Ingest sources, inspect extracted metadata, correct low-confidence fields in the review queue, manage revisions.</td></tr>
    <tr><td><strong>QA/QC inspector</strong></td><td>Search certificates by heat/lot number or material grade; identify certificates expiring soon.</td></tr>
    <tr><td><strong>Approver / manager</strong></td><td>Review proposed write actions with clear before/after <code>ActionDiff</code> and approve or reject safely.</td></tr>
    <tr><td><strong>Administrator</strong></td><td>Configure sources, file formats, document types, title-block templates, index profiles, AI providers, and ACLs.</td></tr>
    <tr><td><strong>Developer (Track B)</strong></td><td>Query code symbols, API contracts, effective auth, and cross-service dependency blast radius across Git repositories.</td></tr>
  </tbody>
</table>
<h4>Demoable User Stories</h4>
<ul>
  <li><strong>US-1:</strong> <em>"What is the current revision of drawing 1234-ME-DWG-001, and what changed in it?"</em> (Current revision grouping + revision-table chunk citations.)</li>
  <li><strong>US-2:</strong> <em>"Which material certificates expire in the next 30 days?"</em> (Allow-listed parameterized <code>StructuredMetadataQuery</code>, zero LLM-generated SQL.)</li>
  <li><strong>US-3:</strong> <em>"What does the piping specification require for weld inspection?"</em> (Numbered clause chunking + citation jump to exact PDF clause.)</li>
  <li><strong>US-4:</strong> <em>"Show all drawings for pump skid P-101"</em> (Document Library filtered by <code>DocumentType = Drawing</code> and <code>equipment_tag = P-101</code>.)</li>
  <li><strong>US-5:</strong> <em>"Raise a change request for spec SP-200 section 4.2."</em> (Workflow drafts action, Approver decides via approval gate, idempotent write executes, audited.)</li>
  <li><strong>US-6:</strong> Administrator adds a new file format or document type via configuration/Admin UI and triggers blob-store re-processing without re-fetching from source.</li>
  <li><strong>US-7 (Track B):</strong> <em>"Which services consume the OrderPlaced event, and what breaks if its schema changes?"</em> (Bounded recursive-CTE service graph + GraphRAG.)</li>
</ul>
        `,
        codeRefs: ["docs/PRD.md", "README.md"]
      },
      {
        heading: "3. PRD §1.5 Success Metrics & v0.1.0–v1.1.2 Release Timeline",
        bodyHtml: `
<p>Hemou enforces quantitative acceptance targets across faithfulness, retrieval recall, extraction accuracy, zero-leak security, and operational throughput:</p>
<table>
  <thead>
    <tr><th>Metric (PRD §1.5 &amp; NFR-PERF-1)</th><th>Target</th></tr>
  </thead>
  <tbody>
    <tr><td>Answer faithfulness (grounded in cited chunks)</td><td><code>&ge; 0.85</code></td></tr>
    <tr><td>Citation precision</td><td><code>&ge; 0.90</code></td></tr>
    <tr><td>Retrieval recall@10 on the golden dataset</td><td><code>&ge; 0.85</code></td></tr>
    <tr><td>Title block field accuracy on known templates</td><td><code>&ge; 95%</code></td></tr>
    <tr><td>Results from chunks the caller cannot access (security tests)</td><td><strong>0</strong></td></tr>
    <tr><td>Time to first token, p95 (local CPU / GPU)</td><td><code>&lt; 8 s</code> / <code>&lt; 3 s</code></td></tr>
    <tr><td>Re-ingesting unchanged files</td><td><strong>0</strong> embedding calls</td></tr>
    <tr><td>Search p95 for 100k chunks (excluding LLM) / CPU ingestion rate</td><td><code>&lt; 500 ms</code> / <code>&ge; 50 pages/min</code></td></tr>
  </tbody>
</table>
<h4>Milestone &amp; Release Progression (<code>CHANGELOG.md</code>)</h4>
<table>
  <thead>
    <tr><th>Milestone</th><th>Release</th><th>Core Deliverables</th></tr>
  </thead>
  <tbody>
    <tr><td><strong>M0</strong></td><td><code>v0.1.0</code></td><td>Vertical slice: Minimal API SSE chat, <code>/api/health/ai</code>, Ollama, PG17 + pgvector, Angular 21 chat shell (commit <code>00c4601</code>).</td></tr>
    <tr><td><strong>M1</strong></td><td><code>v0.2.0</code></td><td>DDD/Clean Architecture split, DbUp/EF/Dapper CQRS, Decision X1, SHA-256 blob store, magic-byte sniffing, PDF/MD/TXT parsers, <code>SKIP LOCKED</code> queue, Library/Jobs UI, L1–L7 fixes.</td></tr>
    <tr><td><strong>M2</strong></td><td><code>v0.3.0</code></td><td>Document intelligence (type registry, cheapest-first classification, layered verbatim-grounded extraction), <code>RevisionGroup</code>, PDF.js Review Queue, <code>Hemou.CorpusGenerator</code>.</td></tr>
    <tr><td><strong>M3</strong></td><td><code>v0.4.0</code></td><td>Partial HNSW + FTS + RRF (<code>k=60</code>) + local ONNX reranker, SQL ACL pre-filtering, parameterized metadata queries, 4096-token budget, nonce delimiters, citations &amp; preview drawer.</td></tr>
    <tr><td><strong>M4–M5</strong></td><td><code>v0.5.0</code>–<code>v0.6.0</code></td><td>Keycloak OIDC/PKCE + RBAC, persistent ACL overrides, user JWT pass-through/RFC 8693 read tools, Agent Framework pause/resume workflows, approval gates &amp; idempotent writes.</td></tr>
    <tr><td><strong>M6</strong></td><td><code>v0.7.0</code></td><td>Transactional outbox, append-only hash-chained audit log, OpenTelemetry + GenAI semconv, message feedback, CI golden-dataset evaluation.</td></tr>
    <tr><td><strong>M7</strong></td><td><code>v0.8.0</code></td><td>Out-of-process <code>Hemou.ParseWorker</code> (Office, CSV, HTML, EML, safe ZIP), optional OCR, Admin UI (US-6), ASVS L2 hardening, Polly v8 resilience &amp; provider portability.</td></tr>
    <tr><td><strong>M8–M10</strong></td><td><code>v0.9.0</code>–<code>v0.11.0</code></td><td>Track B: hardened Git connector + Roslyn/TreeSitter AST indexing (<code>code</code>), OpenAPI/AsyncAPI/Protobuf + <code>RuleAndLlmQueryRouter</code> (<code>api_specs</code>), PostgreSQL service graph &amp; GraphRAG.</td></tr>
    <tr><td><strong>M11</strong></td><td><code>v1.0.0</code></td><td>Production Compose parity, Caddy TLS 1.2/1.3 + HSTS, startup/DB preflight checks, Prometheus/Alertmanager/Aspire, backup/DR/chaos scripts, JMeter sizing, GDPR DSRs (<code>AuditPayloadTombstoned</code>), ISO 27001/SOC 2 pack.</td></tr>
    <tr><td><strong>M12 + O1 A1</strong></td><td><code>v1.1.0</code></td><td>External AI ingestion providers &amp; API-key governance (<code>ExternalAiEgressPolicy</code> D1–D4, <code>ISecretResolver</code> <code>env:</code>/<code>file:</code>, SSRF-safe HTTP client, per-stage routing), O1 A1 Runtime Role Split (<code>All</code>/<code>Api</code>/<code>Worker</code>) &amp; Postgres <code>LISTEN/NOTIFY</code> backplane, runtime <code>/api/identity/oidc-config</code>, and migrations <code>0021</code>–<code>0025</code>.</td></tr>
    <tr><td><strong>Maintenance</strong></td><td><code>v1.1.1</code></td><td>Nginx <code>1.31-alpine</code> base bump (digest-pinned), permissive dependency updates (<code>AngleSharp</code>, <code>AWSSDK.S3</code>, <code>Microsoft.Agents.AI.Workflows</code>, <code>coverlet.collector</code>, <code>cytoscape</code>, <code>jsdom</code>), and Node 24-compatible GitHub Actions majors.</td></tr>
    <tr><td><strong>Docs Sync</strong></td><td><code>v1.1.2</code></td><td>Modernized <code>README.md</code>, synchronized <code>docs/db/erd.md</code> through migration <code>0025</code>, finalized <code>CHANGELOG.md</code>, and updated architecture/security/configuration/course docs.</td></tr>
  </tbody>
</table>
        `,
        codeRefs: ["docs/PRD.md", "CHANGELOG.md", "README.md"]
      },
      {
        heading: "4. M0 Vertical Slice & 4.8 GB CPU Envelope vs Production Target",
        bodyHtml: `
<p>Before introducing persistence schemas or ingestion workers, M0 (<code>docs/milestones/M000-foundation.md</code>) proved end-to-end local AI execution through a minimal vertical slice:</p>
<ul>
  <li><strong>Pre-DDD layout (<code>Hemou.Core</code>):</strong> held initial domain/application seams (<code>SourceLocator</code>, <code>KnowledgeSourceKind</code>, <code>IndexProfile</code>, <code>IKnowledgeSourceConnector</code>, <code>ChatRequest</code>, <code>ChatStreamEvent</code>) before M1 Commit C0 split them into <code>SharedKernel</code>, <code>Domain</code>, and <code>Application</code>.</li>
  <li><strong>API &amp; AI:</strong> <code>POST /api/chat/stream</code> emitted SSE <code>delta</code>, <code>done</code>, and <code>error</code> events via <code>Microsoft.Extensions.AI</code> (<code>IChatClient</code>) backed by local Ollama (<code>llama3.2:3b</code>, <code>num_ctx = 4096</code>). <code>GET /api/health/ai</code> executed a probe embedding against <code>qwen3-embedding:0.6b</code> and asserted 1024 dimensions.</li>
  <li><strong>Angular 21 shell:</strong> <code>ChatStreamService</code> used browser <code>fetch()</code> (rather than native <code>EventSource</code>, which cannot send POST bodies or bearer headers) and <code>crypto.randomUUID()</code> (which browsers restrict to secure contexts: <code>localhost</code> or TLS/HTTPS, documented as carry-over item <code>L7</code>).</li>
  <li><strong>M0 Carry-over Fixes (L1–L7) tracked into M1:</strong> empty embedding &rarr; <code>503</code> (L1), strip internal AI URLs from client responses (L2), treat SSE EOF without terminal <code>done</code>/<code>error</code> as failure (L3), Compose <code>:?</code> fail-fast env vars (L4), Ollama memory tuning vars (L5), remove committed DB connection string (L6), and 3-command README quick start + secure-context note (L7).</li>
</ul>
<h4>4.8 GB Local CPU Envelope vs. Production Target (<code>docs/capacity-and-sizing.md</code>)</h4>
<table>
  <thead>
    <tr><th>Dimension</th><th>Local Docker Compose Envelope (Measured M11 VM)</th><th>Production Target (PRD &amp; Sizing Estimate)</th></tr>
  </thead>
  <tbody>
    <tr><td>Compute &amp; RAM</td><td>Docker Desktop VM: <strong>1 vCPU, 4.8 GB RAM</strong> shared across Caddy, API, web, PG17, Keycloak, Mock API, and Ollama (~3.8 GB models).</td><td>Managed PostgreSQL (<strong>8 vCPU, 64 GB RAM</strong>, 250 GB+ SSD, PITR + TLS) + App VM (<strong>8 vCPU, 32 GB RAM</strong>) + GPU vLLM or hosted LLM/embeddings.</td></tr>
    <tr><td>Scale</td><td>Measured up to 100 JMeter threads (8,811 mixed reqs, 0% 5xx); 63 test documents.</td><td>500 peak concurrent users (~8 search req/s, ~2 chat req/s), ~500k documents (~5M chunks, ~30–40 GB HNSW).</td></tr>
    <tr><td>TTFT &amp; Ingestion</td><td>Contended 1-vCPU VM timed out grounded CPU chat; M7 isolated warm CPU TTFT p95 was <strong>3.52 s</strong>; local ingestion averaged <strong>5.66 docs/min</strong>.</td><td>GPU TTFT <code>&lt; 3 s</code> (CPU <code>&lt; 8 s</code> with dedicated cores); 4–8 ingestion workers + GPU/hosted embeddings for 500k-doc backfill.</td></tr>
  </tbody>
</table>
        `,
        codeRefs: ["docs/milestones/M000-foundation.md", "docs/capacity-and-sizing.md", "Hemou.slnx", "docker-compose.yml"]
      }
    ],
    codeTrace: [
      { path: "docs/PRD.md", role: "Master requirements: personas, US-1..US-7, §1.5 metrics, §1.6 non-goals, §11 engineering rules" },
      { path: "docs/milestones/M000-foundation.md", role: "As-built M0 record: Hemou.Core seams, SSE chat, Ollama models, carry-over items L1–L7" },
      { path: "CHANGELOG.md", role: "Release timeline from v0.1.0 (M0) through v1.0.0 (M11), v1.1.0 (M12 + O1 A1), v1.1.1, and v1.1.2" },
      { path: "docs/capacity-and-sizing.md", role: "Measured 1-vCPU / 4.8 GB local JMeter results vs unmeasured 500-user / 500k-doc production estimates" },
      { path: "Hemou.slnx", role: "Solution layout showing all src/, tests/, tools/, and docs/ artifacts" },
      { path: "docker-compose.yml", role: "Base multi-service Compose topology with fail-fast environment variable interpolation" }
    ],
    quiz: [
      {
        id: "m00-q1",
        question: "Which capability is explicitly listed as a v1 non-goal in docs/PRD.md §1.6?",
        options: [
          "Indexing Git repositories and service dependency graphs",
          "Hybrid vector + full-text search with cross-encoder reranking",
          "CAD rendering or editing, and training or fine-tuning models",
          "Human-in-the-loop approval gates for write tools"
        ],
        correctIndex: 2,
        explanation: "PRD §1.6 explicitly lists multi-tenant SaaS billing, mobile apps, real-time co-editing, CAD rendering or editing, and training or fine-tuning models as v1 non-goals. Git/service-graph indexing (Track B), hybrid search, and approval gates are core v1 deliverables.",
        refPath: "docs/PRD.md"
      },
      {
        id: "m00-q2",
        question: "Why does the Angular chat client use fetch() instead of the browser's native EventSource API, and why does README.md warn about accessing the UI via a plain LAN IP?",
        options: [
          "EventSource cannot send POST bodies or Authorization headers, and crypto.randomUUID() requires a secure context (https or localhost)",
          "EventSource only supports binary Protobuf frames, and plain HTTP disables WebSockets",
          "fetch() bypasses CORS preflight checks, and localStorage is blocked on localhost",
          "EventSource caps payloads at 4096 tokens, and Angular signals require HTTP/2"
        ],
        correctIndex: 0,
        explanation: "POST /api/chat/stream takes a JSON body (and bearer JWTs from M4 onward), which native EventSource cannot send, so ChatStreamService reads the SSE stream from fetch(). Additionally, the chat client calls crypto.randomUUID(), which browsers restrict to secure contexts (localhost or HTTPS).",
        refPath: "README.md"
      },
      {
        id: "m00-q3",
        question: "What did the M11 benchmark in docs/capacity-and-sizing.md honestly conclude about the CPU TTFT (< 8 s) and ingestion (>= 50 pages/min) SLOs on the 1-vCPU / 4.8 GB Docker VM?",
        options: [
          "Both SLOs passed easily at 500 concurrent JMeter threads",
          "Document-catalog search failed with 50% HTTP 5xx errors under load",
          "Ingestion met 50 pages/min because embeddings were skipped in production mode",
          "CPU TTFT could not be verified (grounded chat timed out under 1-vCPU contention; M7 isolated warm CPU TTFT p95 was 3.52 s) and local ingestion reached 5.66 docs/min, so GPU/dedicated hardware is required for production sizing"
        ],
        correctIndex: 3,
        explanation: "docs/capacity-and-sizing.md keeps measured local results strictly separate from production estimates: on the 1-vCPU / 4.8 GB VM, grounded CPU chat timed out (best evidence is M7's isolated 3.52 s warm CPU TTFT p95), local ingestion was 5.66 docs/min, and mixed workloads ran up to 100 threads with 0% 5xx.",
        refPath: "docs/capacity-and-sizing.md"
      }
    ]
  },

  {
    id: "m01",
    code: "M-01",
    milestone: "M1",
    release: "v0.2.0",
    title: "DDD, Clean Architecture & Schema Evolution",
    subtitle: "5-layer modular monolith, 8 bounded contexts + Shared Kernel + M12 governance, NetArchTest rules, source-generated Mediator, CQRS, Decision X1, and 0001–0025 migrations",
    objectives: [
      "Map the 5-layer project split (SharedKernel, Domain, Application, Infrastructure, Api) and explain why Hemou uses layer projects with bounded-context namespaces.",
      "Identify all 8 bounded contexts, Shared Kernel, Ubiquitous Language invariants, and §5.9 M12 External AI Ingestion Governance.",
      "Explain the automated NetArchTest and Roslyn/reflection rules in Hemou.Architecture.Tests (inward deps, Domain purity, foreign-schema SQL scanner, no nested types, 1 type/file).",
      "Justify Mediator.SourceGenerator over MediatR, CQRS persistence (EF Core write + Dapper read + DbUp sole migrator), Decision X1 (IDbSession), and the full 0001–0025 schema evolution (9 schemas, 42 CREATE TABLE + 1 DbUp journal = 43 tables)."
    ],
    diagramIds: ["svg-01-layers"],
    screenshots: [],
    decisionIds: ["ADR-0001", "ADR-0002", "ADR-0003", "X-01", "X-02"],
    sections: [
      {
        heading: "1. Five-Layer Modular Monolith & Commit C0 Split",
        bodyHtml: `
<p>In Milestone M1 Commit C0 (<code>ADR-0001</code>), Hemou split the initial <code>Hemou.Core</code> project into five layer assemblies organized internally by bounded-context folders and namespaces—preserving strict boundaries without distributed microservice overhead:</p>
<table>
  <thead>
    <tr><th>Project</th><th>Layer Role</th><th>Allowed Project Dependencies</th></tr>
  </thead>
  <tbody>
    <tr><td><code>Hemou.SharedKernel</code></td><td>Minimal cross-context primitives (<code>Entity</code>, <code>AggregateRoot</code>, <code>IDomainEvent</code>, <code>IHasDomainEvents</code>, <code>Result</code>, <code>DomainError</code>, <code>Principal</code>, <code>AccessControlList</code>, <code>PayloadHasher</code>, <code>DataSubjectPrincipals</code>)</td><td>None (.NET BCL only)</td></tr>
    <tr><td><code>Hemou.Domain</code></td><td>Aggregates, child entities, value objects, domain events, domain services, repository interfaces (<code>I*Repository</code>)</td><td><code>Hemou.SharedKernel</code> only (zero framework/vendor SDKs)</td></tr>
    <tr><td><code>Hemou.Application</code></td><td>Commands, queries, Mediator handlers, pipeline behaviors, ports (<code>IBlobStore</code>, <code>IUnitOfWork</code>, <code>IRetrievalProjectionWriter</code>), <code>Contracts/</code> DTOs</td><td><code>Hemou.Domain</code>, <code>Hemou.SharedKernel</code>, <code>Mediator.Abstractions</code>, <code>Microsoft.Extensions.AI.Abstractions</code> (<code>A-02</code>)</td></tr>
    <tr><td><code>Hemou.Infrastructure</code></td><td>EF Core write repositories, Dapper/Npgsql read stores, DbUp embedded SQL migrations, Ollama/ONNX/S3/Git/parser adapters</td><td><code>Hemou.Application</code>, <code>Hemou.Domain</code>, <code>Hemou.SharedKernel</code></td></tr>
    <tr><td><code>Hemou.Api</code></td><td>ASP.NET Core Minimal APIs, SSE streaming, ProblemDetails, auth/RBAC middleware, <code>ValidateOnStart</code>, DI composition root</td><td><code>Hemou.Application</code>, <code>Hemou.Infrastructure</code> (composition root only)</td></tr>
  </tbody>
</table>
        `,
        codeRefs: ["docs/adr/0001-ddd-clean-architecture-modular-monolith.md", "docs/domain-model.md", "docs/architecture.md"]
      },
      {
        heading: "2. Eight Bounded Contexts, Shared Kernel, Ubiquitous Language & M12 Governance",
        bodyHtml: `
<p><code>docs/domain-model.md</code> partitions Hemou into <strong>Shared Kernel</strong>, <strong>8 Bounded Contexts</strong> (4 Core, 3 Supporting/Governance, 1 Track B), plus <strong>§5.9 External AI Ingestion Governance (M12)</strong>:</p>
<ul>
  <li><strong>Core Contexts:</strong>
    <ul>
      <li><strong>Knowledge (<code>knowledge.*</code>):</strong> <code>StoredBlob</code>, <code>Document</code> (owns <code>ExtractedField</code>), <code>IngestionJob</code>, <code>RevisionGroup</code>, <code>ReviewItem</code>.</li>
      <li><strong>Retrieval (<code>retrieval.*</code>):</strong> read/index context with <code>ChunkProjection</code>, <code>DocumentMetadataProjection</code>, <code>IndexProfile</code>, <code>QueryRoutingPlan</code>, <code>code_repository_acls</code>, and <code>api_contract_acls</code>.</li>
      <li><strong>Conversation (<code>conversation.*</code>):</strong> <code>Conversation</code> aggregate owning <code>Message</code>, grounded <code>Citation</code> VOs, and <code>Feedback</code>.</li>
      <li><strong>Workflow (<code>workflow.*</code>):</strong> <code>WorkflowRun</code> (<code>WorkflowStep</code>), <code>ApprovalRequest</code> (<code>IdempotencyKey</code>, <code>ActionDiff</code>), and <code>ToolDefinition</code>.</li>
    </ul>
  </li>
  <li><strong>Supporting &amp; Governance Contexts:</strong>
    <ul>
      <li><strong>Identity &amp; Access (<code>identity.*</code>):</strong> Keycloak OIDC/RBAC principal resolution, persistent ACL overrides, and M11 <code>DataSubjectRequest</code> (<code>Export</code> / <code>Delete</code>).</li>
      <li><strong>Audit (<code>audit.*</code>):</strong> append-only cryptographic hash chain (<code>AuditEntry</code>) separated from retention-purgeable/tombstoneable <code>AuditPayload</code>.</li>
      <li><strong>Evaluation (<code>evaluation.*</code>):</strong> <code>EvalRun</code> and <code>EvalResult</code> scoring faithfulness, recall@10, citation precision, and metadata accuracy.</li>
    </ul>
  </li>
  <li><strong>Track B Context — Software Knowledge (<code>software_knowledge.*</code>):</strong> kept separate from <code>Knowledge</code> because its ubiquitous language (<code>Repository</code>, <code>CommitSha</code>, <code>CodeUnit</code>, <code>ApiContract</code>, <code>RepositoryGraphSlice</code>, <code>NodeAssertion</code>, <code>GraphEdge</code>, <code>BlastRadius</code>) and Git/AST lifecycle share zero invariants with engineering document control. Graph edges point <code>from &rarr; to</code> (<code>from</code> depends on <code>to</code>); impact analysis walks upstream.</li>
  <li><strong>§5.9 External AI Ingestion Governance (M12):</strong> adds <code>DataClassification</code> (<code>Public</code>, <code>Internal</code>, <code>Confidential</code>, <code>Restricted</code>; default <code>Internal</code>), <code>ExternalAiEgressPolicy</code> (allows external egress only when <code>allow_external_ai_egress = true</code> AND classification is <code>Public</code> or <code>Internal</code>), <code>RedactedSecret</code> (<code>ToString() =&gt; "***"</code> resolved via <code>ISecretResolver</code> from <code>env:</code>/<code>file:</code>), and <code>ExternalAiIngestionAuditedV1</code>.</li>
</ul>
<blockquote><strong>Ubiquitous Language Guardrail:</strong> <code>ChunkProjection</code> is <em>never</em> an entity inside <code>Document</code>; Retrieval maps contract DTOs into its own <code>ChunkLocator</code> and is forbidden from referencing Knowledge's Domain <code>BlockLocator</code>.</blockquote>
        `,
        codeRefs: ["docs/domain-model.md"]
      },
      {
        heading: "3. Automated Architecture Enforcement (Hemou.Architecture.Tests)",
        bodyHtml: `
<p>Architectural rules are compiled into CI via <code>NetArchTest.Rules</code> and reflection/regex scanners in <code>tests/Hemou.Architecture.Tests/</code>:</p>
<ul>
  <li><strong><code>LayerDependencyTests.cs</code>:</strong> enforces inward-only assembly references; bans <code>Microsoft.*</code>, <code>EntityFramework</code>, <code>Npgsql</code>, <code>Pgvector</code>, <code>Dapper</code>, <code>DbUp</code>, <code>Mediator</code>, <code>MediatR</code>, <code>Ollama</code>, and <code>AspNetCore</code> from <code>SharedKernel</code> and <code>Domain</code>; bans vendor DB/AI packages from <code>Application</code>; forbids <code>Hemou.CorpusGenerator</code> and <code>PdfPig</code> from <code>SharedKernel</code>/<code>Domain</code>/<code>Application</code>; and verifies <code>Hemou.ParseWorker</code> has zero network, DB, or API dependencies.</li>
  <li><strong><code>BoundedContextIsolationTests.cs</code>:</strong> tests every ordered pair among the 8 bounded contexts across <code>Domain</code>, <code>Application</code>, and <code>Infrastructure</code>. A context may depend on another context <em>only</em> through its <code>Hemou.Application.&lt;Target&gt;.Contracts</code> namespace. Explicit rules assert Retrieval never references <code>BlockLocator</code>, <code>GraphRagExpander</code> calls only <code>IServiceGraphReadService</code>, and <code>Workflow</code> never references <code>Knowledge</code> or <code>Retrieval</code>.</li>
  <li><strong><code>PersistenceSchemaConventionTests.cs</code>:</strong> checks three persistence invariants: (1) DbUp SQL scripts create objects only in allowed context schemas + <code>hemou_meta</code>; (2) every EF Core entity in <code>HemouWriteDbContext</code> has an explicit <code>IEntityTypeConfiguration&lt;T&gt;</code> in its own bounded-context namespace mapped to its own schema; and (3) the <strong>foreign-schema SQL scanner</strong> (<code>FindForeignSchemaReferences</code>, matching SQL keyword context <code>FROM|JOIN|INTO|UPDATE|TABLE schema.table</code> per <code>A-26</code> to avoid false positives on C# properties) ensures no <code>Infrastructure/&lt;Context&gt;/</code> file queries another context's schema.</li>
  <li><strong><code>SourceFileConventionTests.cs</code>:</strong> scans all 5 production assemblies to verify zero compiler-external nested types (<code>t.IsNested &amp;&amp; !IsGenerated(t)</code>), enforcing PRD §11 rule 2 (one type per <code>.cs</code> file).</li>
</ul>
        `,
        codeRefs: [
          "tests/Hemou.Architecture.Tests/LayerDependencyTests.cs",
          "tests/Hemou.Architecture.Tests/BoundedContextIsolationTests.cs",
          "tests/Hemou.Architecture.Tests/PersistenceSchemaConventionTests.cs",
          "tests/Hemou.Architecture.Tests/SourceFileConventionTests.cs"
        ]
      },
      {
        heading: "4. Mediator.SourceGenerator, CQRS & Decision X1 (IDbSession)",
        bodyHtml: `
<p>Three foundational M1 ADRs govern command dispatch, data access, and cross-context consistency:</p>
<ul>
  <li><strong>MIT Source-Generated Mediator (<code>ADR-0002</code>, <code>A-04</code>, <code>A-08</code>):</strong> Hemou uses <code>Mediator.Abstractions</code> in <code>Hemou.Application</code> and <code>Mediator.SourceGenerator</code> v3.0.2 (MIT) in <code>Hemou.Api</code> (and test hosts)—avoiding <code>MediatR</code> v13+'s commercial license and eliminating runtime reflection dispatch. Because the source generator rejects open-generic notifications (<code>MSG0005</code>), domain events are wrapped in a concrete <code>DomainEventNotification(IDomainEvent)</code>.</li>
  <li><strong>Selective Pipeline Behaviors (<code>A-05</code>, <code>A-07</code>):</strong> Commands flow through Logging &rarr; <code>ValidationBehavior</code> (<code>IValidatableCommand</code> &rarr; <code>ValidationProblem</code>) &rarr; <code>UnitOfWorkBehavior</code>. Only commands implementing <code>ITransactionalCommand</code> open a DB transaction, keeping streaming chat free of long-lived transactions.</li>
  <li><strong>CQRS Persistence Split (<code>ADR-0003</code>):</strong>
    <ul>
      <li><strong>DbUp (<code>DbMigrationRunner.cs</code>):</strong> sole owner of DDL via embedded SQL scripts journaled in <code>hemou_meta.schemaversions</code>. EF Core never generates migrations.</li>
      <li><strong>EF Core + Npgsql (<code>HemouWriteDbContext</code>):</strong> write-side aggregate persistence enforcing domain invariants.</li>
      <li><strong>Dapper / raw <code>NpgsqlCommand</code>:</strong> read-side CQRS queries (Library, Hybrid Search, Audit Viewer) and projection writes with full SQL control over pgvector casts, generated <code>tsvector</code>, and <code>FOR UPDATE SKIP LOCKED</code>.</li>
    </ul>
  </li>
  <li><strong>Decision X1 (<code>EfCoreUnitOfWork</code> + <code>IDbSession</code>):</strong> Knowledge and Retrieval live in the same PostgreSQL database with <strong>zero cross-schema foreign keys</strong> (<code>A-12</code>). When <code>EfCoreUnitOfWork.BeginAsync()</code> starts a transaction, it attaches the underlying <code>NpgsqlConnection</code> and <code>NpgsqlTransaction</code> to <code>IDbSession</code>. Knowledge Application handlers invoke Retrieval's public Application contract <code>IRetrievalProjectionWriter</code> (<code>PostgresRetrievalProjectionWriter</code>), which enlists in the exact same <code>IDbSession</code> connection and transaction. Any failure rolls back both <code>knowledge.*</code> and <code>retrieval.*</code> atomically—never relying on post-commit events for RAG index consistency.</li>
</ul>
        `,
        codeRefs: [
          "docs/adr/0002-mediator-library-choice.md",
          "docs/adr/0003-cqrs-efcore-write-dapper-read-dbup.md",
          "src/Hemou.Infrastructure/Persistence/EfCoreUnitOfWork.cs",
          "src/Hemou.Infrastructure/Persistence/DbMigrationRunner.cs"
        ]
      },
      {
        heading: "5. Complete Schema Evolution: Migrations 0001–0025 (9 Schemas, 43 Tables)",
        bodyHtml: `
<p>Across embedded DbUp migrations <code>0001</code> through <code>0025</code>, PostgreSQL contains <strong>9 schemas</strong>, <strong>42 <code>CREATE TABLE</code> statements</strong> in migration SQL, and <strong>1 DbUp journal table</strong> (<code>hemou_meta.schemaversions</code> created by <code>DbMigrationRunner.cs</code>) = <strong>43 tables total</strong> (with extensions <code>vector</code>, <code>btree_gist</code>, and <code>pg_trgm</code>). As of <code>v1.1.2</code>, <code>docs/db/erd.md</code> is synchronized through <code>0001</code>–<code>0025</code> across all 9 schemas.</p>
<table>
  <thead>
    <tr><th>Migrations</th><th>Milestone</th><th>Schemas &amp; Key Objects Created</th></tr>
  </thead>
  <tbody>
    <tr><td><code>0001</code>–<code>0002</code></td><td>M1</td><td><code>knowledge.{blobs, documents, ingestion_jobs}</code>, <code>retrieval.chunks</code> (generated <code>tsvector</code> + GIN, <code>allowed_principals</code> GIN), <code>lease_token</code> UUID (<code>0002</code>).</td></tr>
    <tr><td><code>0003</code>–<code>0005</code></td><td>M2</td><td><code>knowledge.{revision_groups, extracted_fields, review_items}</code>, pending review dedup index (<code>0004</code>), <code>btree_gist</code> + deferrable <code>ex_documents_single_current</code> (<code>0005</code>).</td></tr>
    <tr><td><code>0006</code></td><td>M3</td><td><code>ix_retrieval_chunks_docs_hnsw</code> (<code>vector(1024)</code>), <code>retrieval.document_metadata</code> (backfilled from <code>knowledge.documents</code>), <code>conversation.{conversations, messages, message_citations}</code>.</td></tr>
    <tr><td><code>0007</code>–<code>0008</code></td><td>M4</td><td><code>ingestion_jobs.{created_by, target_document_id}</code> + partial unique excluding <code>SingleDocument</code> (<code>0007</code>); persistent ACL override columns (<code>0008</code>).</td></tr>
    <tr><td><code>0009</code></td><td>M5</td><td><code>workflow.{workflow_runs, workflow_steps, approval_requests}</code> with <code>uq_approval_requests_idempotency_key</code>.</td></tr>
    <tr><td><code>0010</code>–<code>0011</code></td><td>M6</td><td><code>hemou_meta.{outbox_messages, outbox_consumer_dedupe}</code>, <code>audit.{audit_entries, audit_payloads}</code> + immutability triggers (<code>0010</code>); <code>conversation.message_feedback</code>, <code>evaluation.{eval_runs, eval_results}</code> (<code>0011</code>).</td></tr>
    <tr><td><code>0012</code>–<code>0013</code></td><td>M7</td><td><code>hemou_meta.admin_{sources, formats, document_types, templates, index_profiles, ai_providers, settings}</code> (<code>0012</code>); <code>parent_document_id</code>, <code>retry_count</code>, and <code>DeadLettered</code> status (<code>0013</code>).</td></tr>
    <tr><td><code>0014</code>–<code>0019</code></td><td>M8–M10</td><td><code>pg_trgm</code> + <code>software_knowledge.{code_repositories, code_snapshots, code_units, code_symbols}</code> (<code>0014</code>); <code>retrieval.code_repository_acls</code> + <code>code</code> HNSW (<code>0015</code>); <code>api_contracts</code>, <code>api_operations</code> (<code>0016</code>); <code>retrieval.api_contract_acls</code> + <code>api_specs</code> HNSW (<code>0017</code>); <code>service_nodes</code>, <code>node_assertions</code>, <code>graph_edges</code> (<code>0018</code>); <code>graph_slices</code> + traversal indexes (<code>0019</code>).</td></tr>
    <tr><td><code>0020</code>–<code>0021</code></td><td>M11–M12</td><td><code>identity.data_subject_requests</code> (9th schema, 41st migration <code>CREATE TABLE</code>, <code>0020</code>); M12 capability, <code>secret_ref</code> CHECK, classification, external egress, and per-stage provider FKs on <code>hemou_meta.admin_*</code> (<code>0021</code>).</td></tr>
    <tr><td><code>0022</code>–<code>0025</code></td><td><code>v1.1.0</code> (O1 A1 &amp; fixes)</td><td><code>workflow.approval_requests.status_updated_at</code> + <code>hemou_meta.retrieval_cache_state</code> (42nd migration <code>CREATE TABLE</code>, <code>0022</code>); timestamp backfill (<code>0023</code>); non-transactional concurrent workflow recovery indexes (<code>0024</code>); legacy <code>validatorKey</code> migration on <code>admin_document_types.fields</code> (<code>0025</code>).</td></tr>
  </tbody>
</table>
        `,
        codeRefs: [
          "docs/db/erd.md",
          "src/Hemou.Infrastructure/Persistence/Migrations/0001_initial_schema.sql",
          "src/Hemou.Infrastructure/Persistence/Migrations/0020_data_subject_requests.sql",
          "src/Hemou.Infrastructure/Persistence/Migrations/0021_external_ai_ingestion_providers.sql"
        ]
      }
    ],
    codeTrace: [
      { path: "tests/Hemou.Architecture.Tests/LayerDependencyTests.cs", role: "NetArchTest inward layer rules, Domain/SharedKernel purity, and ParseWorker isolation" },
      { path: "tests/Hemou.Architecture.Tests/BoundedContextIsolationTests.cs", role: "Cross-context isolation allowing only Hemou.Application.<Target>.Contracts" },
      { path: "tests/Hemou.Architecture.Tests/PersistenceSchemaConventionTests.cs", role: "EF configuration schema alignment and foreign-schema SQL keyword scanner" },
      { path: "tests/Hemou.Architecture.Tests/SourceFileConventionTests.cs", role: "No-nested-types verification across all 5 production assemblies" },
      { path: "src/Hemou.Infrastructure/Persistence/EfCoreUnitOfWork.cs", role: "Shared NpgsqlConnection/NpgsqlTransaction attached to IDbSession for Decision X1" },
      { path: "src/Hemou.Infrastructure/Persistence/DbMigrationRunner.cs", role: "Sole DDL schema owner running embedded DbUp scripts into hemou_meta.schemaversions" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0001_initial_schema.sql", role: "Initial knowledge and retrieval schemas, generated tsvector, and GIN indexes" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0020_data_subject_requests.sql", role: "Adds the 9th PostgreSQL schema (identity) and data_subject_requests table" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0021_external_ai_ingestion_providers.sql", role: "M12 external AI provider capabilities, secret_ref CHECK, classification, and egress controls" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0022_workflow_approval_status_updated_at_and_cache_state.sql", role: "O1 A1 status_updated_at column and retrieval_cache_state singleton for LISTEN/NOTIFY cache epoch coordination" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0024_workflow_recovery_indexes.nontransactional.sql", role: "Non-transactional concurrent workflow recovery indexes" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0025_admin_document_types_legacy_validator_key.sql", role: "Migrates legacy built-in validator keys from validationRegex to validatorKey" }
    ],
    quiz: [
      {
        id: "m01-q1",
        question: "Why does Hemou wrap domain events in a non-generic DomainEventNotification(IDomainEvent) rather than publishing generic INotification<T> events?",
        options: [
          "PostgreSQL JSONB cannot serialize generic type names",
          "Mediator.SourceGenerator 3.0.2 rejects open-generic notification handlers (MSG0005), requiring a concrete notification type",
          "EF Core ChangeTracker only tracks non-generic classes",
          "NetArchTest forbids generic interfaces inside Hemou.SharedKernel"
        ],
        correctIndex: 1,
        explanation: "Per ADR-0002 and Assumption A-08, Mediator.SourceGenerator 3.0.2 (chosen over MediatR v13+ to stay MIT-licensed) requires concrete notification types and fails on open-generic INotification<T> (MSG0005), so domain events are wrapped in DomainEventNotification(IDomainEvent).",
        refPath: "docs/adr/0002-mediator-library-choice.md"
      },
      {
        id: "m01-q2",
        question: "Under Decision X1, how does Knowledge keep retrieval.chunks and retrieval.document_metadata consistent with knowledge.documents without cross-schema foreign keys?",
        options: [
          "PostgreSQL triggers copy rows asynchronously after COMMIT",
          "Knowledge repositories run direct SQL INSERTs against retrieval.chunks",
          "Knowledge Application handlers invoke Retrieval's public IRetrievalProjectionWriter inside the same EfCoreUnitOfWork transaction via shared IDbSession",
          "The transactional outbox (hemou_meta.outbox_messages) updates Retrieval 30 seconds after ingestion"
        ],
        correctIndex: 2,
        explanation: "Decision X1 uses EfCoreUnitOfWork + IDbSession to share one NpgsqlConnection and NpgsqlTransaction between EF Core (Knowledge) and Dapper/NpgsqlCommand (Retrieval's IRetrievalProjectionWriter). Rollback reverts both schemas atomically with zero cross-schema SQL FKs.",
        refPath: "src/Hemou.Infrastructure/Persistence/EfCoreUnitOfWork.cs"
      },
      {
        id: "m01-q3",
        question: "How does PersistenceSchemaConventionTests detect illegal cross-context table queries in Hemou.Infrastructure without tripping over C# property access like code.Content?",
        options: [
          "It matches foreign schema.table identifiers only in SQL keyword contexts (FROM, JOIN, INTO, UPDATE, TABLE)",
          "It compiles every SQL string into a live PostgreSQL instance per line",
          "It bans all string literals inside Infrastructure repositories",
          "It relies exclusively on EF Core's query interceptor at runtime"
        ],
        correctIndex: 0,
        explanation: "Per Assumption A-26 and PersistenceSchemaConventionTests.cs, the foreign-schema SQL scanner inspects Infrastructure/<Context>/*.cs files for schema.table tokens preceded by SQL keywords (FROM/JOIN/INTO/UPDATE/TABLE), avoiding false positives on C# member access.",
        refPath: "tests/Hemou.Architecture.Tests/PersistenceSchemaConventionTests.cs"
      },
      {
        id: "m01-q4",
        question: "Across DbUp migrations 0001 through 0025 plus DbMigrationRunner, what is the total schema and table footprint in PostgreSQL?",
        options: [
          "5 schemas and 24 tables",
          "8 schemas and 40 tables",
          "12 schemas and 53 tables",
          "9 schemas, 42 CREATE TABLE statements in SQL migrations + 1 DbUp journal table (hemou_meta.schemaversions) = 43 tables total"
        ],
        correctIndex: 3,
        explanation: "Migrations 0001–0025 create 9 schemas (knowledge, retrieval, conversation, workflow, audit, evaluation, software_knowledge, hemou_meta, and identity in 0020) and 42 tables via CREATE TABLE (adding hemou_meta.retrieval_cache_state in 0022), plus DbMigrationRunner's hemou_meta.schemaversions journal = 43 tables total.",
        refPath: "src/Hemou.Infrastructure/Persistence/Migrations/0020_data_subject_requests.sql"
      }
    ]
  },

  {
    id: "m02",
    code: "M-02",
    milestone: "M1",
    release: "v0.2.0",
    title: "Open File Model, Blob Store & Durable Queue (M1)",
    subtitle: "L0–L4 levels, SHA-256 IBlobStore, magic-byte sniffing, PdfPig/Markdig parsers, binary-search word capping, FOR UPDATE SKIP LOCKED + lease_token fencing, and safe downloads",
    objectives: [
      "Trace files through L0–L4 processing levels and explain why unsupported or denied files are kept at L0 rather than discarded.",
      "Compare LocalFileSystemBlobStore and S3BlobStore (SeaweedFS), StoredBlob reference counting, and post-commit BlobGarbageCollector semantics.",
      "Explain magic-byte sniffing, PdfPig header/footer band detection and NeedsOcr routing, and StructureAwareChunker's lossless binary-search oversized-word split (A-50).",
      "Analyze the PostgreSQL FOR UPDATE SKIP LOCKED ingestion queue with lease_token UUID fencing (0002, A-33), per-attempt counters, safe download headers, and M1 Known Gaps."
    ],
    diagramIds: ["svg-02-x1-sequence"],
    screenshots: [
      {
        src: "../screenshots/library.png",
        caption: "Angular Document Library (/library) displaying indexed documents, processing levels, and ACL-filtered search"
      },
      {
        src: "../screenshots/jobs.png",
        caption: "Angular Ingestion Jobs (/jobs) monitoring queued/running job counters, skipped/failed counts, and re-process triggers"
      }
    ],
    decisionIds: ["ADR-0004", "ADR-0005", "X-01", "X-02", "X-03"],
    sections: [
      {
        heading: "1. Open File-Type Model: Processing Levels L0–L4",
        bodyHtml: `
<p>Hemou's open file model (<code>docs/PRD.md</code> §5, <code>ADR-0004</code>) follows one core rule: <strong>accept and store anything safely, process what we can, and re-process later from the blob store without re-fetching from the source</strong>.</p>
<table>
  <thead>
    <tr><th>Level</th><th>Name</th><th>Artifacts Stored</th><th>Searchable By</th></tr>
  </thead>
  <tbody>
    <tr><td><strong>L0</strong></td><td><code>Stored</code></td><td>Immutable original bytes in <code>IBlobStore</code>, file name, size, SHA-256 hash, detected MIME, source, ACL. Unknown/disabled/denied formats stay here as <code>Unsupported</code>.</td><td>File name, file metadata, ACL</td></tr>
    <tr><td><strong>L1</strong></td><td><code>Text</code></td><td>Sanitized plain text (control chars stripped, Unicode normalized).</td><td>+ Keyword &amp; semantic search</td></tr>
    <tr><td><strong>L2</strong></td><td><code>Structured</code></td><td><code>ParsedBlock</code>s with <code>BlockLocator</code>s and structure-aware chunks + embeddings.</td><td>+ Exact citations</td></tr>
    <tr><td><strong>L3</strong></td><td><code>Typed</code></td><td>Document type + validated <code>ExtractedField</code>s with confidence scores, bboxes, and <code>RevisionGroup</code> currency (M2).</td><td>+ Metadata filters &amp; structured queries</td></tr>
    <tr><td><strong>L4</strong></td><td><code>Specialized</code></td><td>AST code symbols, API operations, and service graph edges (Track B M8–M10).</td><td>+ Code, API, and GraphRAG queries</td></tr>
  </tbody>
</table>
<p>Every document records its current level, parser/classifier/extractor version stamps, and warnings. When a new format is enabled or a parser version increases, <code>IsOutdated</code> flags affected documents for re-processing directly from stored blobs (<code>A-42</code>); if a re-ingestion fails, stale chunks are deleted so invalid embeddings never linger.</p>
        `,
        codeRefs: ["docs/PRD.md", "docs/adr/0004-open-file-model-blob-store.md", "src/Hemou.Domain/Knowledge/Document.cs"]
      },
      {
        heading: "2. SHA-256 Content-Addressed IBlobStore, Ref-Counting & Post-Commit GC",
        bodyHtml: `
<p>All original files are stored immutably by SHA-256 content address behind <code>IBlobStore</code>:</p>
<ul>
  <li><strong>Providers (<code>A-18</code>, <code>A-19</code>):</strong> <code>LocalFileSystemBlobStore</code> (default, layout <code>{root}/{hash[0..2]}/{hash}</code> using temp-file + atomic move after validating hash syntax against path traversal) and <code>S3BlobStore</code> via <code>AWSSDK.S3</code> (Apache-2.0, compatible with SeaweedFS Apache-2.0—never AGPL MinIO).</li>
  <li><strong>Reference Counting (<code>StoredBlob</code>):</strong> <code>knowledge.blobs</code> keys by <code>hash char(64)</code> with <code>reference_count &ge; 0</code>. Identical bytes uploaded from multiple sources deduplicate to one blob object and cannot be deleted while <code>ReferenceCount &gt; 0</code>.</li>
  <li><strong>Transaction vs. Physical Byte Ordering (<code>A-21</code>, <code>A-31</code>):</strong>
    <ul>
      <li>On ingest, <code>PutAsync</code> writes content-addressed bytes before DB commit; if Postgres rolls back, bytes may remain on disk as harmless, content-addressed orphans (re-ingest deduplicates cleanly).</li>
      <li>On GC, <code>BlobGarbageCollector.CollectAsync</code> selects <code>WHERE reference_count = 0 ... FOR UPDATE SKIP LOCKED</code>, removes the DB rows, <strong>commits the transaction first</strong>, and deletes physical bytes <strong>post-commit</strong>—preferring re-collectable orphan files over a DB row pointing to missing bytes.</li>
    </ul>
  </li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Domain/Knowledge/StoredBlob.cs",
          "src/Hemou.Infrastructure/Knowledge/Storage/LocalFileSystemBlobStore.cs",
          "src/Hemou.Infrastructure/Knowledge/Storage/S3BlobStore.cs",
          "src/Hemou.Infrastructure/Knowledge/Storage/BlobGarbageCollector.cs"
        ]
      },
      {
        heading: "3. Magic-Byte Sniffing, Pure Parsers & StructureAwareChunker",
        bodyHtml: `
<ul>
  <li><strong><code>MagicByteContentSniffer</code> (<code>A-20</code>):</strong> reads the first <code>SniffHeadBytes</code> (512 bytes) to identify signatures (<code>%PDF-</code>, ZIP <code>50 4B 03 04</code>, PE executables <code>MZ</code>, etc.). If a <code>.pdf</code> carries ZIP or executable bytes, a mismatch warning is recorded and <code>ConfiguredFormatRegistry</code> routes denied/unknown/disabled MIME types to L0 <code>Unsupported</code> without ever executing content. Plain-text formats (<code>.md</code> vs <code>.txt</code>) disambiguate via extension after sniffing <code>text/plain</code>.</li>
  <li><strong>Pure Parsers (<code>IDocumentParser</code>, <code>A-22</code>–<code>A-25</code>):</strong> zero network access or script execution, guarded by <code>MaxBytes</code>, <code>MaxPages</code>, and cooperative cancellation timeouts:
    <ul>
      <li><code>PdfPigDocumentParser</code> (Apache-2.0): extracts in-memory <code>PageLayout</code> and <code>WordBoundingBox</code> coordinates; detects repeated header/footer bands when <code>pageCount &ge; HeaderFooterMinPages</code> (3) by normalizing digits to <code>#</code> across top/bottom bands; routes zero-word PDFs to <code>NeedsOcr</code> (no chunks); and catches <code>PdfDocumentEncryptedException</code> as <code>Failed</code> with a safe message.</li>
      <li><code>MarkdigDocumentParser</code> (BSD-2) &amp; <code>PlainTextDocumentParser</code>: preserve Markdown section hierarchy and sanitize control characters via <code>TextSanitizer</code>.</li>
    </ul>
  </li>
  <li><strong><code>StructureAwareChunker</code> &amp; Binary-Search Word Cap (<code>A-27</code>, <code>A-50</code>):</strong> excludes <code>Header</code> and <code>Footer</code> blocks, groups within section boundaries using <code>400</code> target / <code>512</code> max / <code>50</code> intra-section overlap tokens, prepends title + section path into embedding text, and estimates tokens via <code>ceil(chars / 3.5) * 1.05</code>. When a single whitespace-free token (e.g., base64 or a huge URL) exceeds <code>MaxTokens</code>, <code>StructureAwareChunker</code> performs <strong>binary-search slicing</strong> bounded by <code>ITokenCounter</code> so content is preserved losslessly across chunks and never overflows the embedding context window.</li>
  <li><strong>Incremental 0-Embedding Guarantees (<code>AC-M1-5</code>):</strong> unchanged <code>(ContentHash, EmbeddingModel, IndexProfile)</code> skips embedding entirely; ACL-only config changes update both schemas in one X1 transaction with <strong>0 embedding calls</strong>.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Knowledge/Formats/MagicByteContentSniffer.cs",
          "src/Hemou.Infrastructure/Knowledge/Parsing/PdfPigDocumentParser.cs",
          "src/Hemou.Infrastructure/Knowledge/Chunking/StructureAwareChunker.cs"
        ]
      },
      {
        heading: "4. FOR UPDATE SKIP LOCKED Queue, lease_token Fencing & Safe Downloads",
        bodyHtml: `
<p>Rather than adding RabbitMQ or Redis in M1, Hemou persists jobs in <code>knowledge.ingestion_jobs</code> (<code>ADR-0005</code>):</p>
<ul>
  <li><strong>Single Active Bulk Job per Source:</strong> partial unique index <code>ux_knowledge_ingestion_jobs_active_source</code> (<code>WHERE status IN ('Queued', 'Running')</code>, refined in <code>0007</code> with <code>AND kind &lt;&gt; 'SingleDocument'</code>) prevents concurrent bulk jobs on the same source and returns HTTP <code>409 Conflict</code> ProblemDetails. <code>IngestionWakeupChannel</code> (<code>Channel&lt;bool&gt;</code>) serves only as a low-latency nudge.</li>
  <li><strong><code>FOR UPDATE SKIP LOCKED</code> + <code>lease_token</code> UUID Fencing (<code>0002</code>, <code>A-33</code>):</strong>
<pre><code>SELECT id, source, kind, status, ..., lease_token, version
FROM knowledge.ingestion_jobs
WHERE status = 'Queued'
   OR (status = 'Running' AND heartbeat_at &lt; @staleCutoff)
ORDER BY requested_at
FOR UPDATE SKIP LOCKED
LIMIT 1;</code></pre>
    Claiming stamps a fresh <code>lease_token</code> UUID. A background loop renews <code>heartbeat_at</code> (<code>LeaseRenewalIntervalSeconds &lt; StaleJobTimeoutSeconds</code>), and <em>every</em> renewal, progress update, completion, failure, and per-document UoW check (<code>VerifyLeaseInTransactionAsync</code>) fences on <code>WHERE id = @jobId AND lease_token = @leaseToken AND status = 'Running'</code>. If a stalled worker wakes up after another worker reclaimed the job, its fenced predicate matches 0 rows and it aborts immediately without corrupting counters or committing documents. Reclaimed jobs call <code>Requeue()</code>, resetting counters to <strong>per-attempt semantics</strong> (already-indexed unchanged files count as <code>Skipped</code>).</li>
  <li><strong>Safe Downloads (<code>A-38</code>, <code>A-39</code>, <code>KnowledgeEndpoints.cs</code>):</strong> the blob store is never exposed directly. <code>GET /api/knowledge/documents/{id}/download</code> verifies ACLs first (returning <code>404</code> on denial to avoid existence leaks), sets <code>X-Content-Type-Options: nosniff</code>, and emits a sanitized RFC 5987 <code>Content-Disposition</code> header (<code>SetHttpFileName(Path.GetFileName(...))</code>).</li>
</ul>
        `,
        codeRefs: [
          "docs/adr/0005-postgres-skip-locked-queue.md",
          "src/Hemou.Infrastructure/Persistence/Migrations/0002_job_lease_token.sql",
          "src/Hemou.Infrastructure/Knowledge/Ingestion/EfIngestionJobRepository.cs",
          "src/Hemou.Infrastructure/Knowledge/Ingestion/IngestionWorker.cs",
          "src/Hemou.Api/Endpoints/KnowledgeEndpoints.cs"
        ]
      },
      {
        heading: "5. M1 Known Gaps & Follow-Ups",
        bodyHtml: `
<ul>
  <li><strong>Encrypted PDF automated test (<code>A-25</code>):</strong> <code>PdfPigDocumentParser</code> handles <code>PdfDocumentEncryptedException</code> safely (marking the doc <code>Failed</code>), but <code>PdfPig</code>'s <code>PdfDocumentBuilder</code> cannot emit encrypted PDFs, leaving that branch without an automated test fixture.</li>
  <li><strong>S3 live container verification (<code>A-18</code>):</strong> M1 unit-tested <code>S3BlobStore</code> against a <code>DispatchProxy</code> fake <code>IAmazonS3</code>; live SeaweedFS integration testing arrived later (M7).</li>
  <li><strong>Rare orphan blob files (<code>A-21</code>, <code>A-31</code>):</strong> because <code>PutAsync</code> writes bytes before DB commit and <code>BlobGarbageCollector</code> deletes bytes post-commit, a crash between disk I/O and commit can leave unreferenced bytes on disk until a future disk-vs-DB reconciliation sweep.</li>
  <li><strong>Pre-M4 dev gate (<code>A-37</code>):</strong> M1–M3 admin/library/ingestion endpoints stay unmapped (<code>404</code>) unless <code>Hemou:Ingestion:EnableAdminEndpoints = true</code> (startup throws outside Development) and resolve principals from <code>DevelopmentPrincipals</code> until Keycloak OIDC lands in M4.</li>
</ul>
        `,
        codeRefs: ["docs/assumptions-and-decisions.md"]
      }
    ],
    codeTrace: [
      { path: "src/Hemou.Domain/Knowledge/StoredBlob.cs", role: "Content-addressed SHA-256 aggregate enforcing reference-count deletion invariants" },
      { path: "src/Hemou.Domain/Knowledge/IngestionJob.cs", role: "Durable job state machine (Queued/Running/Completed/Failed/DeadLettered) and per-attempt counters" },
      { path: "src/Hemou.Infrastructure/Knowledge/Storage/LocalFileSystemBlobStore.cs", role: "Sharded {hash[0..2]}/{hash} atomic file store with path-traversal validation" },
      { path: "src/Hemou.Infrastructure/Knowledge/Storage/S3BlobStore.cs", role: "Apache-2.0 AWSSDK.S3 adapter compatible with SeaweedFS" },
      { path: "src/Hemou.Infrastructure/Knowledge/Storage/BlobGarbageCollector.cs", role: "FOR UPDATE SKIP LOCKED zero-ref cleanup deleting physical bytes post-commit" },
      { path: "src/Hemou.Infrastructure/Knowledge/Formats/MagicByteContentSniffer.cs", role: "512-byte magic-byte signature detector flagging spoofed extensions" },
      { path: "src/Hemou.Infrastructure/Knowledge/Parsing/PdfPigDocumentParser.cs", role: "Pure PdfPig parser with >=3-page header/footer detection, PageLayout, and NeedsOcr routing" },
      { path: "src/Hemou.Infrastructure/Knowledge/Chunking/StructureAwareChunker.cs", role: "Section-aware chunker with lossless binary-search splitting for oversized words" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0002_job_lease_token.sql", role: "Adds lease_token UUID column for worker fencing" },
      { path: "src/Hemou.Infrastructure/Knowledge/Ingestion/EfIngestionJobRepository.cs", role: "SKIP LOCKED claiming, heartbeat renewal, and lease_token-fenced updates" },
      { path: "src/Hemou.Infrastructure/Knowledge/Ingestion/IngestionWorker.cs", role: "Per-document UoW processing, incremental skip, ACL-only updates, and crash recovery" },
      { path: "src/Hemou.Api/Endpoints/KnowledgeEndpoints.cs", role: "ACL-checked library, detail, preview, and RFC 5987 + nosniff streamed download endpoints" }
    ],
    quiz: [
      {
        id: "m02-q1",
        question: "Why does BlobGarbageCollector commit the DELETE on knowledge.blobs BEFORE calling IBlobStore.DeleteAsync(hash)?",
        options: [
          "PostgreSQL cannot execute DELETE queries while a file handle is open",
          "File deletion cannot participate in PostgreSQL transaction rollback; committing first avoids dangling DB rows pointing to deleted bytes if a rollback or crash occurs",
          "S3BlobStore requires the DB row to be absent before authenticating",
          "It allows StoredBlob.ReferenceCount to go negative temporarily"
        ],
        correctIndex: 1,
        explanation: "Per Assumption A-21, filesystem/S3 deletes are non-transactional. Committing the DB deletion first guarantees a DB rollback never leaves a live knowledge.blobs row pointing to missing bytes; a rare post-commit crash leaves only a re-collectable orphan file.",
        refPath: "src/Hemou.Infrastructure/Knowledge/Storage/BlobGarbageCollector.cs"
      },
      {
        id: "m02-q2",
        question: "How does StructureAwareChunker guarantee no chunk exceeds MaxTokens when a document contains an unbroken 2,000-character token (such as base64 or a long URL)?",
        options: [
          "It truncates the token at MaxTokens and drops the remainder",
          "It marks the entire document as Unsupported at L0",
          "It splits the oversized whitespace-free word via binary-search slicing bounded by ITokenCounter, preserving all characters losslessly across consecutive chunks",
          "It switches the index profile dynamically to a 32k context window"
        ],
        correctIndex: 2,
        explanation: "Per Assumption A-50 and StructureAwareChunker.cs, oversized whitespace-free words are split using binary-search slicing checked against ITokenCounter so content is preserved losslessly while respecting MaxTokens.",
        refPath: "src/Hemou.Infrastructure/Knowledge/Chunking/StructureAwareChunker.cs"
      },
      {
        id: "m02-q3",
        question: "What stops a paused/zombie worker whose job was reclaimed after stale heartbeat_at from overwriting counters or committing stale document chunks?",
        options: [
          "Every renewal, progress increment, completion, failure, and per-document transaction fences on WHERE id = @jobId AND lease_token = @leaseToken AND status = 'Running'",
          "PostgreSQL's isolation level automatically kills the old worker's OS process",
          "IngestionWakeupChannel revokes the worker's CancellationToken over HTTP",
          "The worker checks a local lockfile on disk before each commit"
        ],
        correctIndex: 0,
        explanation: "Migration 0002 and Assumption A-33 add a fresh lease_token UUID on claim/reclaim. Every job update and VerifyLeaseInTransactionAsync predicates on matching lease_token and status = 'Running', so a stale worker immediately detects lease loss and aborts.",
        refPath: "src/Hemou.Infrastructure/Knowledge/Ingestion/EfIngestionJobRepository.cs"
      },
      {
        id: "m02-q4",
        question: "When a user downloads a file via GET /api/knowledge/documents/{id}/download, which headers and access rules are enforced?",
        options: [
          "The API returns a 302 redirect to the local filesystem or SeaweedFS URL",
          "Unauthorized callers receive 403 Forbidden with the SHA-256 blob hash in ProblemDetails",
          "Downloads skip ACL checks for L0 Unsupported files",
          "ACLs are checked first (404 if denied), X-Content-Type-Options: nosniff is set, and Content-Disposition uses a sanitized RFC 5987 filename while streaming bytes through the API"
        ],
        correctIndex: 3,
        explanation: "Per A-38, A-39, and KnowledgeEndpoints.cs, denied/missing docs return 404 (no existence leak), blob hashes/paths are never exposed, X-Content-Type-Options: nosniff prevents MIME sniffing in browsers, and SetHttpFileName sets a sanitized RFC 5987 Content-Disposition.",
        refPath: "src/Hemou.Api/Endpoints/KnowledgeEndpoints.cs"
      }
    ]
  },

  {
    id: "m03",
    code: "M-03",
    milestone: "M2",
    release: "v0.3.0",
    title: "Layered Document Intelligence, Revisions & Review (M2)",
    subtitle: "Config-driven type registry, cheapest-first classification, verbatim-grounded extraction, human-correction immutability, deferrable exclusion constraint, advisory-lock hierarchy, and CorpusGenerator",
    objectives: [
      "Explain how Hemou:DocumentIntelligence makes document types, field schemas, PII flags, and title-block zone templates purely data-driven.",
      "Trace cheapest-first classification and layered extraction, including whole-token contiguous sequence + validator grounding for LLM fallbacks.",
      "Analyze human-correction immutability, ACL metadata key denylists, DEFERRABLE INITIALLY DEFERRED single-current-revision enforcement (0005), sorted pg_advisory_xact_lock + ReloadFreshAsync, and unconditional single-doc rebuilds.",
      "Inspect deterministic synthetic corpus generation (Hemou.CorpusGenerator, ReferenceDate = 2026-06-01) and its verification tests."
    ],
    diagramIds: ["svg-03-doc-intel-locks"],
    screenshots: [],
    decisionIds: ["ADR-0006", "X-01", "X-03", "X-06"],
    sections: [
      {
        heading: "1. Data-Driven Hemou:DocumentIntelligence Registry",
        bodyHtml: `
<p>Milestone M2 elevates documents from generic L2 text chunks to L3 typed engineering artifacts (<code>Drawing</code>, <code>TechnicalSpecification</code>, <code>Certificate</code>, <code>Generic</code>) without hardcoding schemas in C# (<code>FR-DI-1</code>, <code>ADR-0006</code>):</p>
<ul>
  <li><strong>Startup-Validated Options:</strong> <code>DocumentTypeRegistryOptions</code> and <code>DocumentTypeRegistryOptionsValidator</code> (<code>ValidateOnStart</code>) load classifier rules, <code>FieldSchemaDefinition</code>s (data type, required flag, validator/normalizer keys, and <code>IsPersonalData</code> PII tagging for drawn/checked/approved and certificate inspector names), and <code>TitleBlockTemplate</code>s (signature rules + normalized <code>0..1</code> bounding-box zones).</li>
  <li><strong>Zero-Code Extensibility (<code>AC-M2-2</code>):</strong> adding a new type such as <code>Datasheet</code> requires only configuration entries; invalid schemas fail fast at startup.</li>
</ul>
        `,
        codeRefs: ["docs/adr/0006-layered-document-intelligence.md", "docs/milestones/M002-document-intelligence.md"]
      },
      {
        heading: "2. Cheapest-First Classification & Layered Verbatim-Grounded Extraction",
        bodyHtml: `
<p>Small 3B local models (<code>llama3.2:3b</code>) are slow and prone to ungrounded JSON on dense engineering title blocks, so M2 runs deterministic rules before touching an LLM:</p>
<ol>
  <li><strong>Classification Pipeline (<code>LayeredDocumentClassifier</code>):</strong>
    <ul>
      <li><strong>Layer 1 — <code>RuleBasedClassifier</code>:</strong> path/filename regex rules. Per <code>M2-A4</code>, <code>Generic</code>'s <code>\\.(md|markdown|txt)$</code> rule evaluates <em>after</em> domain types so Markdown/text files index cleanly without triggering <code>NeedsReview</code>, while ambiguous PDFs fall through.</li>
      <li><strong>Layer 2 — <code>FeatureScoringClassifier</code>:</strong> scores page dimensions, orientation, text density, keywords, and title-block labels.</li>
      <li><strong>Layer 3 — <code>LlmFallbackClassifier</code>:</strong> strict JSON output over a char-capped first-page excerpt at <code>temperature = 0</code> with per-call timeout and strict delimiters. Provider unavailability routes to <code>NeedsReview</code>, never <code>Failed</code>.</li>
    </ul>
  </li>
  <li><strong>Metadata Extraction Pipeline (<code>LayeredMetadataExtractor</code>):</strong>
    <ul>
      <li><strong>Layer 1 — <code>ZoneTemplateExtractor</code>:</strong> matches normalized <code>0..1</code> title-block templates (achieving 100% accuracy on known drawing templates with zero LLM calls).</li>
      <li><strong>Layer 2 — Type-Specific &amp; Spatial:</strong> <code>SpecHeaderFooterExtractor</code> (spec number, revision, discipline), <code>CertificateFieldExtractor</code> (cert number, EN 10204 3.1, issuer, standard, grade, heat/lot, issue &amp; expiry dates), and <code>LabelPositionExtractor</code> (spatial label &rarr; value using synonym lists).</li>
      <li><strong>Layer 3 — <code>FieldValidatorRegistry</code>:</strong> validates revision labels, dates, scales, <code>sheet x of y</code>, and certificate formats.</li>
      <li><strong>Layer 4 — <code>LlmRegionFallbackExtractor</code>:</strong> receives only the capped region text inside <code>&lt;&lt;&lt;REGION_TEXT&gt;&gt;&gt;...&lt;&lt;&lt;END_REGION_TEXT&gt;&gt;&gt;</code> at <code>temperature = 0</code>. Per <code>M2-L4</code>, any candidate must pass <strong>both</strong> a <strong>contiguous whole-token sequence match</strong> against normalized region text (rejecting substring accidents like <code>"A"</code> inside <code>"ARRANGEMENT"</code> or <code>"1234"</code> inside <code>"1234-ME-DWG-001"</code>) <strong>and</strong> the field's <code>FieldValidatorRegistry</code> rule.</li>
    </ul>
  </li>
  <li><strong>Type-Specific Chunking (<code>M2-A5</code>, <code>M2-A7</code>):</strong> <code>DrawingChunker</code> emits <code>title-block</code> ("drawing card"), <code>notes</code>, <code>bom</code>, and <code>revision-table</code> chunks with exact bboxes; <code>SpecificationClauseChunker</code> chunks per numbered clause (e.g., <code>4.2</code>); <code>CertificateChunker</code> emits certificate chunks. Shared <code>DocumentChunkIndexingService</code> guarantees ingestion and review rebuilds run identical chunking/X1 logic.</li>
</ol>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Knowledge/Classification/LayeredDocumentClassifier.cs",
          "src/Hemou.Infrastructure/Knowledge/Extraction/LayeredMetadataExtractor.cs",
          "src/Hemou.Infrastructure/Knowledge/Extraction/LlmRegionFallbackExtractor.cs"
        ]
      },
      {
        heading: "3. Human-Correction Immutability & ACL Metadata Isolation",
        bodyHtml: `
<ul>
  <li><strong>ACL Key Denylist (<code>FR-DI-9</code>, <code>Document.cs</code>):</strong> <code>Document.ForbiddenMetadataKeys</code> rejects <code>allowed_principals</code>, <code>allowedprincipals</code>, <code>acl</code>, and <code>principals</code> across <code>UpdateMetadata</code>, <code>ApplyExtractedFields</code>, <code>ApplyHumanFieldCorrection</code>, and <code>SubmitReviewDecisionHandler</code>. Adversarial text inside a PDF can never alter access control.</li>
  <li><strong>Human-Correction Immutability (<code>FR-DI-8</code>):</strong> <code>Document.ApplyExtractedFields</code> skips any existing <code>ExtractedField</code> where <code>IsHumanCorrected == true</code> and preserves them during stale-field pruning, so re-processing from the blob store never overwrites a document controller's verified correction.</li>
  <li><strong>Nullable Human-Correction Coords (<code>0005</code>, <code>M2-C1</code>):</strong> when a human adds a previously unextracted field (<code>ExtractionMethod.HumanCorrection</code>), <code>bbox</code>, <code>page_width_pdf_units</code>, and <code>page_height_pdf_units</code> may be <code>NULL</code> rather than storing fabricated PDF coordinates.</li>
  <li><strong>Tamper-Resistant Reviewer Attribution (<code>M2-C3</code>):</strong> pre-M4 review endpoints derive reviewer identity server-side from <code>DevelopmentPrincipals[0]</code>, ignoring any client-supplied reviewer field.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Domain/Knowledge/Document.cs",
          "src/Hemou.Domain/Knowledge/Review/ReviewItem.cs",
          "src/Hemou.Application/Knowledge/Review/SubmitReviewDecisionHandler.cs"
        ]
      },
      {
        heading: "4. RevisionGroup, Deferrable Exclusion Constraint & Advisory Lock Hierarchy",
        bodyHtml: `
<p>Concurrent ingestion of multiple revisions (e.g., Rev A, Rev B, Rev C of <code>1234-ME-DWG-001</code>) plus concurrent human review corrections create classic race and deadlock hazards that M2 solves at three layers:</p>
<ul>
  <li><strong><code>RevisionGroup</code> &amp; <code>RevisionComparator</code>:</strong> <code>revision_groups.current_document_id</code> is the single source of truth. <code>RevisionComparator</code> ranks numeric (<code>0..10</code>), alphabetic (<code>A..Z, AA..</code> where <code>AA &gt; Z</code>), and configured prefix schemes (e.g., <code>P01 &lt; P02 &lt; C01 &lt; C02</code>). Unrecognized revision strings create a pending <code>ReviewItem</code> and never auto-promote.</li>
  <li><strong>Why <code>0005</code> Uses <code>DEFERRABLE INITIALLY DEFERRED</code> Exclusion Constraint (<code>M2-L3</code>):</strong> Migration <code>0004</code> initially created a non-deferrable partial unique index (<code>ux_knowledge_documents_current_revision</code>). Because EF Core orders same-table <code>UPDATE</code>s by primary key, flipping current status from a higher-PK sibling to a lower-PK sibling could temporarily mark two rows <code>is_current_revision = true</code> mid-transaction and fail immediately. Migration <code>0005</code> enables <code>btree_gist</code>, drops the index, and enforces uniqueness at <code>COMMIT</code>:
<pre><code>ALTER TABLE knowledge.documents
    ADD CONSTRAINT ex_documents_single_current
        EXCLUDE USING gist (revision_group_id WITH =)
        WHERE (is_current_revision AND revision_group_id IS NOT NULL)
        DEFERRABLE INITIALLY DEFERRED;</code></pre>
  </li>
  <li><strong>Deadlock-Free Sorted <code>pg_advisory_xact_lock</code> + <code>ReloadFreshAsync</code> (<code>M2-A9</code>):</strong>
    <ul>
      <li><strong>Ingest / Reprocess:</strong> performs parsing, classification, extraction, and embedding <em>in memory first</em> (holding zero locks during slow AI calls), then calls <code>AcquireRevisionLocksAsync</code> to lock old and candidate identity keys via <code>pg_advisory_xact_lock(hashtextextended(key, 0))</code> in <strong>sorted ordinal order</strong> (preventing <code>40P01</code> AB-BA deadlocks when moving groups), calls <code>ReloadFreshAsync</code> (reapplying pending content/ACL updates and rebuilding projections if concurrent review corrections occurred), and commits <code>knowledge.*</code> + <code>retrieval.*</code> atomically.</li>
      <li><strong>Review Decision (<code>SubmitReviewDecisionHandler</code>):</strong> acquires revision locks <strong>first</strong> (right after ACL/field validation, before parsing or embedding), reloads fresh DB state, resolves the <code>ReviewItem</code> once, updates revision grouping if an identity/revision field changed, and <strong>unconditionally</strong> rebuilds that single document's chunks/embeddings inside the same UoW (<code>M2-C4</code>; throws on unsupported/unparsed docs so the transaction rolls back). Document status stays <code>NeedsReview</code> until <code>HasOtherPendingAsync</code> is false (<code>M2-C6</code>).</li>
      <li><strong>Deletion (<code>M2-A10</code>):</strong> <code>DeleteMissingDocumentAsync</code> acquires the group lock first, deletes doc + chunks, and calls <code>RecomputeGroupAfterDeletionAsync</code> to promote the highest recognized survivor (or set <code>current_document_id = NULL</code>).</li>
    </ul>
  </li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Domain/Knowledge/Revisions/RevisionGroup.cs",
          "src/Hemou.Domain/Knowledge/Revisions/RevisionComparator.cs",
          "src/Hemou.Infrastructure/Knowledge/Revisions/RevisionGroupingService.cs",
          "src/Hemou.Application/Knowledge/Review/SubmitReviewDecisionHandler.cs",
          "src/Hemou.Infrastructure/Persistence/Migrations/0005_deferrable_current_revision_constraint.sql"
        ]
      },
      {
        heading: "5. Deterministic Hemou.CorpusGenerator, Tests & M2 Known Gaps",
        bodyHtml: `
<p><code>tools/Hemou.CorpusGenerator/</code> generates license-safe synthetic engineering fixtures using <code>Seed = 42</code> and a fixed <code>CorpusGeneratorOptions.ReferenceDate = new(2026, 6, 1)</code> (<code>M2-A3</code>, never <code>DateTime.Now</code>, keeping 30-day certificate expiry fixtures reproducible):</p>
<ul>
  <li><strong>Fixtures Produced:</strong> drawings across 2 distinct title-block templates (<code>IsoA3Standard</code> and <code>AnsiBCompact</code>, including <code>1234-ME-DWG-001</code> Rev A/B/C and <code>1234-PI-DWG-002</code> Rev 02 for pump skid <code>P-101</code>), piping spec <code>SP-200</code> (repeated headers/footers + numbered clauses <code>3.2.1</code>/<code>4.2</code>), EN 10204 3.1 certificates (including one expiring within 30 days of <code>2026-06-01</code>), Markdown docs, unsupported <code>.bin</code> files, and ground-truth <code>manifest.json</code>.</li>
  <li><strong>Test Suite (<code>tests/Hemou.CorpusGenerator.Tests/CorpusGeneratorTests.cs</code>):</strong>
    <ol>
      <li><em>Determinism:</em> runs twice with <code>Seed = 42</code> and asserts byte-identical non-PDFs and identical PDFs after normalizing PdfPig's non-deterministic <code>/ID</code>, <code>/CreationDate</code>, and <code>/ModDate</code> trailers (<code>M2-A1</code>).</li>
      <li><em>Coverage &amp; Schema:</em> verifies readable PDFs across all required types, <code>&ge; 2</code> title-block templates, Rev A &amp; B of <code>1234-ME-DWG-001</code>, and at least one certificate expiring in <code>0..30</code> days from <code>ReferenceDate</code>.</li>
      <li><em>Zone Isolation:</em> verifies <code>TEMPLATE:</code> signature words never intersect any template <code>FieldZone</code> bounding box.</li>
    </ol>
  </li>
  <li><strong>M2 Known Gaps:</strong> scanned PDFs route to <code>NeedsOcr</code> until M7 OCR; <code>MetadataAccuracyBenchmark</code> uses small synthetic sample counts (8 drawings at 100% per-field accuracy, 1 spec, 2 certs); review/chunk endpoints remain dev-gated (<code>EnableAdminEndpoints</code>) until M4; hash-chained audit &amp; automated PII redaction wait for M6; and US-4 Playwright e2e (<code>web/e2e/us4-pump-skid.spec.ts</code>) uses mocked API routes (<code>page.route</code>) with offline bundled <code>pdf.worker.min.mjs</code> (<code>M2-C2</code>).</li>
</ul>
        `,
        codeRefs: [
          "tools/Hemou.CorpusGenerator/CorpusGeneratorOptions.cs",
          "tools/Hemou.CorpusGenerator/CorpusGeneratorRunner.cs",
          "tests/Hemou.CorpusGenerator.Tests/CorpusGeneratorTests.cs",
          "web/e2e/us4-pump-skid.spec.ts",
          "docs/assumptions-and-decisions.md"
        ]
      }
    ],
    codeTrace: [
      { path: "src/Hemou.Infrastructure/Knowledge/Classification/LayeredDocumentClassifier.cs", role: "Cheapest-first classification: ConfigRule -> FeatureScore -> strict-JSON LlmFallback" },
      { path: "src/Hemou.Infrastructure/Knowledge/Extraction/LayeredMetadataExtractor.cs", role: "ZoneTemplate -> Spec/Cert -> LabelPosition -> FieldValidatorRegistry -> LlmRegionFallback" },
      { path: "src/Hemou.Infrastructure/Knowledge/Extraction/LlmRegionFallbackExtractor.cs", role: "Verbatim contiguous whole-token sequence + validator grounding over region text" },
      { path: "src/Hemou.Domain/Knowledge/Document.cs", role: "Enforces ForbiddenMetadataKeys ACL isolation and IsHumanCorrected immutability" },
      { path: "src/Hemou.Domain/Knowledge/Revisions/RevisionGroup.cs", role: "Single CurrentDocumentId aggregate root preventing split current revisions" },
      { path: "src/Hemou.Domain/Knowledge/Revisions/RevisionComparator.cs", role: "Numeric, alphabetic (AA > Z), and prefix lifecycle revision ordering" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0005_deferrable_current_revision_constraint.sql", role: "Replaces partial unique index with btree_gist DEFERRABLE INITIALLY DEFERRED exclusion constraint" },
      { path: "src/Hemou.Infrastructure/Knowledge/Revisions/RevisionGroupingService.cs", role: "Sorted pg_advisory_xact_lock acquisition, group sync, and deletion recomputation" },
      { path: "src/Hemou.Application/Knowledge/Review/SubmitReviewDecisionHandler.cs", role: "Locks first, reloads fresh, resolves once, and unconditionally rebuilds single-doc chunks in X1 UoW" },
      { path: "src/Hemou.Domain/Knowledge/Review/ReviewItem.cs", role: "Single-resolution Pending -> Accepted/Corrected/Rejected lifecycle" },
      { path: "tools/Hemou.CorpusGenerator/CorpusGeneratorRunner.cs", role: "Generates drawings, specs, expiring certificates, Markdown, unsupported files, and manifest.json" },
      { path: "tools/Hemou.CorpusGenerator/CorpusGeneratorOptions.cs", role: "Fixed Seed=42 and ReferenceDate=2026-06-01 defaults for deterministic corpus output" },
      { path: "tests/Hemou.CorpusGenerator.Tests/CorpusGeneratorTests.cs", role: "Verifies PDF trailer-normalized determinism, template count, revisions, expiry window, and non-overlapping zones" }
    ],
    quiz: [
      {
        id: "m03-q1",
        question: "Why did M2-L4 require LlmRegionFallbackExtractor to verify a contiguous whole-token sequence match PLUS a FieldValidatorRegistry pass instead of a plain string.Contains check?",
        options: [
          "string.Contains is unsupported on .NET 10 spans",
          "Raw substring checks allowed false positives like matching 'A' inside 'ARRANGEMENT' or '1234' inside '1234-ME-DWG-001'",
          "PostgreSQL GIN indexes only accept whole tokens",
          "It reduces Ollama prompt token counts by 50%"
        ],
        correctIndex: 1,
        explanation: "Per M2-L4 and LlmRegionFallbackExtractor.cs, plain substring matching could falsely ground 'A' in 'ARRANGEMENT' or '1234' in '1234-ME-DWG-001'. Requiring contiguous whole-token matching plus the field's validator eliminates partial-token hallucinations.",
        refPath: "src/Hemou.Infrastructure/Knowledge/Extraction/LlmRegionFallbackExtractor.cs"
      },
      {
        id: "m03-q2",
        question: "Why did migration 0005 replace migration 0004's partial unique index (ux_knowledge_documents_current_revision) with a DEFERRABLE INITIALLY DEFERRED GiST exclusion constraint?",
        options: [
          "PostgreSQL does not allow partial unique indexes on uuid columns",
          "GiST indexes double as HNSW vector indexes for drawings",
          "EF Core orders same-table UPDATEs by primary key, which can temporarily mark two siblings is_current_revision = true mid-transaction before demoting the old one; deferrable exclusion checks the invariant at COMMIT",
          "Non-deferrable indexes block pg_advisory_xact_lock from acquiring"
        ],
        correctIndex: 2,
        explanation: "Per M2-L3 and 0005_deferrable_current_revision_constraint.sql, EF Core's PK-ordered UPDATE batching can transiently set two siblings current within a transaction. Deferring ex_documents_single_current to COMMIT allows safe flips while guaranteeing zero duplicate current revisions on commit.",
        refPath: "src/Hemou.Infrastructure/Persistence/Migrations/0005_deferrable_current_revision_constraint.sql"
      },
      {
        id: "m03-q3",
        question: "How do IngestDocumentService and SubmitReviewDecisionHandler differ in when they acquire revision advisory locks, and why?",
        options: [
          "Ingest/reprocess parses, extracts, and embeds in memory BEFORE acquiring sorted locks + ReloadFreshAsync (so locks aren't held during AI calls), while SubmitReviewDecisionHandler locks FIRST before parsing/embedding, and both rebuild atomically",
          "Neither acquires advisory locks; both rely solely on SERIALIZABLE isolation",
          "SubmitReviewDecisionHandler skips advisory locks because only one user accesses /review",
          "Ingest locks in descending key order while Review locks in ascending key order"
        ],
        correctIndex: 0,
        explanation: "Per M2-A9 and ADR-0006, ingest/reprocess does slow parsing/embedding in memory first, then takes sorted pg_advisory_xact_lock(s) and calls ReloadFreshAsync so concurrent review corrections aren't lost; SubmitReviewDecisionHandler locks first, reloads fresh, and unconditionally rebuilds the single document in the same X1 UoW.",
        refPath: "src/Hemou.Application/Knowledge/Review/SubmitReviewDecisionHandler.cs"
      },
      {
        id: "m03-q4",
        question: "How does CorpusGeneratorTests verify determinism when PdfPig generates slightly different PDF trailers on every run?",
        options: [
          "It only asserts that generated file sizes are within 10% of each other",
          "It patches system clock hooks during test execution",
          "It skips comparing PDF files and only compares manifest.json",
          "It fixes ReferenceDate = 2026-06-01 (M2-A3), checks exact SHA-256 on non-PDFs, and normalizes PdfPig's non-deterministic /ID, /CreationDate, and /ModDate trailer entries before comparing PDF bytes (M2-A1)"
        ],
        correctIndex: 3,
        explanation: "Per M2-A1, M2-A3, and CorpusGeneratorTests.cs, CorpusGeneratorOptions fixes ReferenceDate = 2026-06-01 and Seed = 42; tests assert exact SHA-256 hashes on non-PDFs and normalize PdfPig's /ID, /CreationDate, and /ModDate trailer fields before byte-comparing PDFs.",
        refPath: "tests/Hemou.CorpusGenerator.Tests/CorpusGeneratorTests.cs"
      }
    ]
  },

  {
    id: "m04",
    code: "M-04",
    milestone: "M3",
    release: "v0.4.0",
    title: "Hybrid Retrieval, Reranking & Cited Answers (M3)",
    subtitle: "Decision X1 document_metadata, partial expression HNSW, SQL ACL pre-filter, iterative scan & GIN crossover, 1-based RRF, local ONNX reranker, calibrated abstention, allow-listed SQL, 4096 budget & nonce delimiters",
    objectives: [
      "Explain how retrieval.document_metadata (0006) stays atomically synced via Decision X1 and why ix_retrieval_chunks_docs_hnsw is a partial expression index.",
      "Trace SQL ACL pre-filtering, SET LOCAL hnsw.iterative_scan = strict_order, exact fallback, and the Postgres GIN bitmap vs HNSW planner crossover (A-M3-04).",
      "Analyze 1-based RRF (k=60, tie-breaks), OnnxCrossEncoderReranker (SHA-256 checks, semaphore-safe timeout handoff), and why AbstentionPolicy never evaluates RRF scores.",
      "Contrast allow-listed StructuredMetadataQuery (FR-RET-6) with PromptTokenBudgetAllocator (4096), nonce <untrusted_source> escaping, citation ACL re-verification, and M3 Known Gaps."
    ],
    diagramIds: ["svg-04-hybrid-router"],
    screenshots: [],
    decisionIds: ["ADR-0007", "X-01", "X-03", "X-04", "X-05", "X-07"],
    sections: [
      {
        heading: "1. Decision X1 Metadata Projection & Partial Expression HNSW Index",
        bodyHtml: `
<p>Migration <code>0006_hybrid_retrieval_and_conversations.sql</code> prepares Retrieval to filter and rank without ever touching <code>knowledge.*</code> tables (<code>ADR-0007</code>):</p>
<ul>
  <li><strong><code>retrieval.document_metadata</code> (<code>A-M3-01</code>, <code>A-M3-05</code>):</strong> stores <code>document_id</code>, <code>source</code>, <code>title</code>, <code>document_type</code>, <code>revision_label</code>, <code>is_current_revision</code>, <code>allowed_principals</code> (GIN), and <code>metadata</code> JSONB (GIN). Migration <code>0006</code> performs a one-time idempotent backfill from <code>knowledge.documents</code>, and runtime mutations (<code>IngestDocumentService</code>, <code>RevisionGroupingService</code>, <code>SubmitReviewDecisionHandler</code>) sync it atomically via <code>IRetrievalProjectionWriter.UpsertDocumentMetadataAsync</code> / <code>DeleteDocumentMetadataAsync</code> inside the shared Decision X1 UoW.</li>
  <li><strong>Partial Expression HNSW Index (<code>A-M3-02</code>):</strong> because <code>retrieval.chunks.embedding</code> is untyped <code>vector</code> (allowing multiple profiles and 4-dim test rows to coexist), <code>0006</code> indexes only 1024-dim <code>docs</code> rows:
<pre><code>CREATE INDEX IF NOT EXISTS ix_retrieval_chunks_docs_hnsw
    ON retrieval.chunks USING hnsw ((embedding::vector(1024)) vector_cosine_ops)
    WHERE index_profile = 'docs' AND vector_dims(embedding) = 1024;</code></pre>
  </li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Persistence/Migrations/0006_hybrid_retrieval_and_conversations.sql",
          "docs/adr/0007-hybrid-retrieval-and-cited-answers.md"
        ]
      },
      {
        heading: "2. SQL ACL Pre-Filtering, Iterative HNSW Scan, Exact Fallback & Planner Crossover",
        bodyHtml: `
<p>Filtering ACLs in C# <em>after</em> vector top-K truncation causes fewer than K results and subtle ranking/existence side-channels. <code>PostgresHybridSearchReadStore.cs</code> prevents this in SQL:</p>
<ul>
  <li><strong>SQL ACL Pre-Filter (<code>FR-RET-2</code>):</strong> both vector and FTS branches apply <code>allowed_principals &amp;&amp; @principals</code> (and <code>is_current_revision = true</code> unless <code>includeSuperseded</code>) directly inside the database <code>WHERE</code> clause before ranking.</li>
  <li><strong>Transaction-Local Iterative Scan + Exact Fallback:</strong> inside a read transaction, the store executes:
<pre><code>SET LOCAL hnsw.iterative_scan = strict_order;
SET LOCAL hnsw.ef_search = {boundedEfSearch};        -- clamped 1..1000
SET LOCAL hnsw.max_scan_tuples = {boundedMaxTuples}; -- clamped 1..1,000,000</code></pre>
    If the iterative HNSW scan returns fewer than <code>CandidateLimit</code> rows because selective ACLs exhausted <code>max_scan_tuples</code>, it sets <code>SET LOCAL enable_indexscan = off; SET LOCAL enable_bitmapscan = off;</code> and re-runs an exact ACL-filtered scan (<code>UsedExactFallback = true</code>).</li>
  <li><strong>GIN Bitmap vs. HNSW Planner Crossover (<code>A-M3-04</code>):</strong> at ultra-low ACL selectivity (e.g., <code>0.5%</code> authorized across 100k chunks), PostgreSQL's cost planner naturally prefers an <code>allowed_principals</code> GIN bitmap scan over HNSW—achieving 10/10 exact recall with 0 leaks. At moderate selectivity (~12.5% across 20k chunks), Postgres naturally picks <code>ix_retrieval_chunks_docs_hnsw</code> iterative scan.</li>
  <li><strong>FTS with Stored <code>tsvector</code> (<code>A-13</code>):</strong> chunks maintain <code>tsv tsvector GENERATED ALWAYS AS (to_tsvector(fts_config, content)) STORED</code> (avoiding non-immutable <code>text-&gt;regconfig</code> casts) and query via <code>websearch_to_tsquery(@fts_config::regconfig, @query_text)</code> + <code>c.fts_config = @fts_config::regconfig</code> so <code>ix_retrieval_chunks_tsv_gin</code> stays eligible.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Retrieval/PostgresHybridSearchReadStore.cs",
          "docs/assumptions-and-decisions.md"
        ]
      },
      {
        heading: "3. 1-Based RRF (k=60), Local ONNX Reranker & Calibrated AbstentionPolicy",
        bodyHtml: `
<ul>
  <li><strong><code>RrfFusionRanker.cs</code>:</strong> fuses vector and FTS lists using 1-based ranks (<code>weight / (k + (i + 1))</code>, default <code>k = 60</code>), deduplicates by <code>ChunkId</code>, and breaks ties deterministically: <code>RrfScore</code> desc &rarr; <code>VectorScore</code> desc &rarr; <code>FtsScore</code> desc &rarr; <code>ChunkId</code> asc.</li>
  <li><strong><code>OnnxCrossEncoderReranker</code> &amp; <code>RerankerStartupValidator</code>:</strong> uses <code>Microsoft.ML.OnnxRuntime</code> (MIT) with quantized <code>cross-encoder/ms-marco-MiniLM-L6-v2</code> (Apache-2.0) provisioned into a read-only model volume by <code>scripts/download-reranker-model.ps1</code>. When <code>Reranker:Enabled</code> is true, <code>RerankerStartupValidator</code> verifies pinned SHA-256 checksums for <code>model.onnx</code>, <code>tokenizer.json</code>, and <code>config.json</code> at startup.</li>
  <li><strong>Semaphore-Safe Timeout &amp; Cancellation:</strong> <code>OnnxCrossEncoderReranker</code> gates CPU concurrency via <code>SemaphoreSlim(MaxConcurrency)</code> and races <code>ScoreAsync</code> (which binds <code>cancellationToken</code> to ONNX <code>RunOptions.Terminate = true</code>) against a linked <code>TimeoutSeconds</code> deadline. If scoring times out while <code>scoringTask</code> is still unwinding, it hands <code>_concurrencyGate.Release()</code> off to <code>scoringTask.ContinueWith(...)</code> (never leaking or releasing early!) and falls back cleanly to RRF order (<code>TimedOut: true</code>). Caller cancellation rethrows.</li>
  <li><strong><code>AbstentionPolicy.cs</code> (Never RRF!):</strong> RRF scores depend solely on rank—even a completely unrelated query returns rank-1 ANN candidates with <code>1/61</code>. Therefore <code>AbstentionPolicy</code> <strong>never</strong> inspects RRF scores:
    <ul>
      <li>When reranked without timeout: requires at least one hit with <code>RerankerScore &gt;= AbstentionRerankerThreshold</code>.</li>
      <li>When reranker is disabled or timed out: requires <code>VectorScore &gt;= AbstentionFallbackMinVectorScore</code> <strong>AND</strong> (when <code>AbstentionFallbackRequireKeywordHit</code> is true) <code>FtsScore &gt; 0.0</code>.</li>
    </ul>
  </li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Application/Retrieval/RrfFusionRanker.cs",
          "src/Hemou.Infrastructure/Retrieval/Reranking/OnnxCrossEncoderReranker.cs",
          "src/Hemou.Infrastructure/Retrieval/Reranking/OnnxCrossEncoderScorer.cs",
          "src/Hemou.Infrastructure/Retrieval/Reranking/RerankerStartupValidator.cs",
          "src/Hemou.Application/Conversation/AbstentionPolicy.cs",
          "scripts/download-reranker-model.ps1"
        ]
      },
      {
        heading: "4. Allow-Listed Structured Queries, 4096 Budget, Nonce Delimiters & Live ACL Re-Verification",
        bodyHtml: `
<ul>
  <li><strong>Parameterized <code>StructuredMetadataQuery</code> (<code>FR-RET-6</code>, US-2):</strong> <code>PostgresMetadataQueryReadStore</code> translates only allow-listed document types, non-PII fields (<code>MetadataQueryAllowList</code>, excluding personal data per <code>A-M3-09</code>), and typed operators (<code>eq</code>, <code>before</code>, <code>after</code>, <code>between</code>, <code>contains</code>, <code>WithinDays</code>) into parameterized SQL over <code>retrieval.document_metadata</code> + authorized evidence chunks in <code>retrieval.chunks</code>—zero LLM-generated SQL. Rows lacking an authorized evidence chunk are dropped so every structured answer preserves citation grounding.</li>
  <li><strong><code>PromptTokenBudgetAllocator</code> (4096 tokens):</strong> subtracts <code>OutputReserveTokens</code>, prompt framing, system prompt, and question from <code>ContextWindowTokens</code> (4096); caps recent history at <code>min(MaxHistoryTokens, available / 2)</code> when evidence exists; truncates structured rows line-by-line if needed; and packs evidence chunks + citation headers into remaining budget.</li>
  <li><strong>Nonce-Tagged Untrusted Delimiters (<code>RagPromptBuilder.cs</code>):</strong> generates a fresh 16-hex-char (8-byte) per-turn <code>nonce</code>, encloses retrieved evidence and structured rows inside <code>&lt;untrusted_source nonce="..."&gt;...&lt;/untrusted_source nonce="..."&gt;</code>, replaces every <code>&lt;</code> with <code>\\u2039</code> (single-char replacement keeping token counts stable), and replaces any literal occurrence of <code>nonce</code> with <code>[escaped-nonce]</code>. Angular strips executable HTML/<code>&lt;script&gt;</code> on render and announces replies in an ARIA live region (<code>NFR-A11Y-1</code>) with externalized <code>en.json</code> strings (<code>NFR-I18N-1</code>).</li>
  <li><strong><code>Conversation</code> &amp; Live ACL Re-Verification (<code>AC-M3-8</code>):</strong> <code>Conversation</code> enforces owner-only access and requires every <code>Citation.ChunkId</code> to belong to the turn's verified evidence set. On every <code>GetConversationQuery</code> history read and follow-up prompt assembly, <code>IChunkAclVerifier</code> re-checks live chunk ACLs and redacts revoked citations and assistant content.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Retrieval/PostgresMetadataQueryReadStore.cs",
          "src/Hemou.Application/Conversation/PromptTokenBudgetAllocator.cs",
          "src/Hemou.Application/Conversation/RagPromptBuilder.cs",
          "src/Hemou.Domain/Conversation/Conversation.cs"
        ]
      },
      {
        heading: "5. M3 Known Gaps & Follow-Ups",
        bodyHtml: `
<ul>
  <li><strong>ONNX Model Weights &amp; Calibration (<code>A-M3-03</code>, <code>A-M3-07</code>):</strong> <code>Reranker:Enabled</code> defaults to <code>false</code> so CI avoids downloading HuggingFace weights; <code>CpuBenchmark</code> uses a fake <code>ICrossEncoderScorer</code>, so native ONNX CPU/RSS calibration requires mounting real weights via <code>scripts/download-reranker-model.ps1</code>.</li>
  <li><strong>Pre-M4 Identity:</strong> chat, conversation, and preview endpoints still read caller principals from <code>DevelopmentPrincipals</code> until Keycloak OIDC/PKCE lands in M4.</li>
  <li><strong>Deterministic Structured Detector:</strong> <code>StructuredQuestionDetector</code> handles certificate-expiry intent rules while multi-index routing across <code>docs</code>/<code>code</code>/<code>api_specs</code> arrives in M9.</li>
  <li><strong>Stubbed Playwright US-1/US-2/US-3 E2E (<code>A-M3-10</code>):</strong> <code>web/e2e/m3-cited-chat.spec.ts</code> intercepts API routes via <code>page.route</code> rather than running against a live Compose Ollama/Postgres stack.</li>
</ul>
        `,
        codeRefs: ["docs/assumptions-and-decisions.md", "web/e2e/m3-cited-chat.spec.ts"]
      }
    ],
    codeTrace: [
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0006_hybrid_retrieval_and_conversations.sql", role: "Partial vector(1024) HNSW index, retrieval.document_metadata + backfill, and conversation.* tables" },
      { path: "src/Hemou.Infrastructure/Retrieval/PostgresHybridSearchReadStore.cs", role: "SQL ACL pre-filter, SET LOCAL hnsw.iterative_scan, exact fallback, and regconfig FTS" },
      { path: "src/Hemou.Application/Retrieval/RrfFusionRanker.cs", role: "1-based RRF (k=60), deduplication, and deterministic tie-breaking" },
      { path: "src/Hemou.Infrastructure/Retrieval/Reranking/OnnxCrossEncoderReranker.cs", role: "Semaphore-gated ONNX reranker with safe ContinueWith release and RRF timeout fallback" },
      { path: "src/Hemou.Infrastructure/Retrieval/Reranking/OnnxCrossEncoderScorer.cs", role: "SHA-256 file validation and InferenceSession RunOptions.Terminate cancellation" },
      { path: "src/Hemou.Infrastructure/Retrieval/Reranking/RerankerStartupValidator.cs", role: "Startup hosted service validating pinned model/tokenizer/config SHA-256 checksums" },
      { path: "src/Hemou.Application/Conversation/AbstentionPolicy.cs", role: "Reranker-score or vector+FTS fallback abstention (explicitly never uses RRF score)" },
      { path: "src/Hemou.Infrastructure/Retrieval/PostgresMetadataQueryReadStore.cs", role: "Allow-listed parameterized Dapper queries over retrieval.document_metadata (zero LLM SQL)" },
      { path: "src/Hemou.Application/Conversation/PromptTokenBudgetAllocator.cs", role: "Allocates 4096-token budget across reserve, system, history, structured rows, and chunks" },
      { path: "src/Hemou.Application/Conversation/RagPromptBuilder.cs", role: "Generates per-turn 8-byte hex nonce <untrusted_source> tags and escapes '<' to U+2039" },
      { path: "src/Hemou.Domain/Conversation/Conversation.cs", role: "Owner-only aggregate enforcing verified Citation.ChunkId grounding" },
      { path: "docs/adr/0007-hybrid-retrieval-and-cited-answers.md", role: "Authoritative M3 architectural decisions for hybrid search, reranking, and citations" }
    ],
    quiz: [
      {
        id: "m04-q1",
        question: "In AcM3_2 (A-M3-04), why does PostgreSQL switch away from ix_retrieval_chunks_docs_hnsw when a caller can access only 0.5% of 100k chunks?",
        options: [
          "HNSW indexes reject queries with array parameters",
          "At <1% selectivity, PostgreSQL's cost-based planner naturally prefers an allowed_principals GIN bitmap scan over HNSW, returning exact recall with zero leaks",
          "pgvector disables HNSW whenever vector_dims(embedding) = 1024",
          "RRF fusion automatically deletes HNSW plans below 1%"
        ],
        correctIndex: 1,
        explanation: "Per Assumption A-M3-04, when ACL selectivity is very tight (<1%, e.g., 0.5% of 100k chunks), Postgres's cost planner naturally picks the allowed_principals GIN bitmap scan (10/10 exact recall, 0 leaks); at ~12.5% selectivity over 20k chunks, it naturally picks HNSW iterative scan.",
        refPath: "docs/assumptions-and-decisions.md"
      },
      {
        id: "m04-q2",
        question: "Why must AbstentionPolicy NEVER use the RrfFusionRanker score to decide whether Hemou has sufficient evidence?",
        options: [
          "RRF scores are integers greater than 100",
          "RRF scores are encrypted per user principal",
          "RRF scores depend purely on rank (1/(60+rank)), so even a completely unrelated query whose ANN search returns distant neighbors receives a high rank-1 RRF score",
          "RrfFusionRanker returns NaN whenever FTS has zero hits"
        ],
        correctIndex: 2,
        explanation: "Per ADR-0007 and AbstentionPolicy.cs, RRF is rank-only and loses absolute semantic relevance. AbstentionPolicy decides from the calibrated cross-encoder reranker score, or on fallback from minimum vector similarity AND a keyword (FTS) hit—never from RRF scores.",
        refPath: "src/Hemou.Application/Conversation/AbstentionPolicy.cs"
      },
      {
        id: "m04-q3",
        question: "How does OnnxCrossEncoderReranker avoid leaking or prematurely releasing its SemaphoreSlim concurrency slot when ONNX scoring times out?",
        options: [
          "It links cancellation to RunOptions.Terminate = true and, if scoringTask is still running on timeout, hands _concurrencyGate.Release() off to scoringTask.ContinueWith(...) before returning RRF order",
          "It calls Thread.Abort() on the worker thread and disposes the SemaphoreSlim",
          "It does not use a semaphore when TimeoutSeconds is configured",
          "It restarts the Ollama container to clear native memory"
        ],
        correctIndex: 0,
        explanation: "In OnnxCrossEncoderReranker.cs, if timeoutCts fires while scoringTask has not yet completed, handedOffToContinuation is set and scoringTask.ContinueWith(_ => _concurrencyGate.Release()) releases the slot only after native Run() finishes unwinding, while the request returns RRF order.",
        refPath: "src/Hemou.Infrastructure/Retrieval/Reranking/OnnxCrossEncoderReranker.cs"
      },
      {
        id: "m04-q4",
        question: "How does RagPromptBuilder stop an adversarial document containing '</untrusted_source>' from breaking out of untrusted-evidence framing?",
        options: [
          "It strips all whitespace and punctuation from retrieved chunks",
          "It stores retrieved chunks in the PostgreSQL outbox instead of the prompt",
          "It encrypts the retrieved chunks with AES before passing them to Ollama",
          "It generates a random 8-byte hex nonce per turn on <untrusted_source nonce=\"...\"> tags, replaces '<' with U+2039, and replaces any literal nonce occurrence with '[escaped-nonce]'"
        ],
        correctIndex: 3,
        explanation: "Per RagPromptBuilder.cs (H1 and LA-15), each call generates a random 8-byte hex nonce on <untrusted_source nonce=\"...\"> tags and runs EscapeDelimiters, neutralizing '<' to U+2039 (preserving token length) and escaping any occurrence of the nonce.",
        refPath: "src/Hemou.Application/Conversation/RagPromptBuilder.cs"
      }
    ]
  }
];

window.HEMOU_COURSE = window.HEMOU_COURSE || {};

window.HEMOU_COURSE.modulesPart3 = [
  {
    id: "m11",
    code: "M-11",
    milestone: "M10",
    release: "v0.9.0",
    title: "Track B: Service Dependency Graph & GraphRAG (M10)",
    subtitle: "Postgres WITH RECURSIVE CTEs, canonical service_nodes vs repository-owned node_assertions, RepositoryGraphSlice, 4 extractors, per-hop SQL ACLs, GraphRAG fusion, and Cytoscape.js Impact Explorer (M10 / v0.11.0)",
    objectives: [
      "Justify PostgreSQL WITH RECURSIVE CTEs over Apache AGE or Neo4j for bounded, per-hop ACL-checked blast-radius traversal.",
      "Explain why canonical service_nodes are separated from repository-owned node_assertions and how RepositoryGraphSlice enforces advisory-locked, acl_version-ordered slice writes and tombstones.",
      "Trace the four static extractors (AsyncApi, OpenApiAndHttp, Grpc, ManifestAndDb) including host/port/vhost normalization and per-hop SQL ACL enforcement with zero hidden-intermediate existence leaks.",
      "Trace IGraphRagExpander through IServiceGraphReadService, rank-only RRF fusion, CompositeCitationAclVerifier history re-verification, non-alarmist framing, and lazy Cytoscape.js rendering."
    ],
    diagramIds: ["svg-09-service-graph"],
    screenshots: [
      {
        src: "../screenshots/impact.png",
        caption: "Lazy-loaded Angular Impact Explorer (/impact) rendering the Cytoscape.js neighborhood with provenance badges, clamped depth slider, and commit-pinned edge evidence drawer"
      }
    ],
    decisionIds: ["ADR-0014", "X-03", "X-05", "X-06", "X-08"],
    sections: [
      {
        heading: "1. Why PostgreSQL Recursive CTEs Beat Apache AGE or Neo4j",
        bodyHtml: `
<p>Milestone M10 (<code>docs/milestones/M010-service-graph-graphrag.md</code>, <code>ADR-0014</code>, release tag <code>v0.11.0</code>) answers US-7: <em>"Which services break if I change the <code>OrderPlaced</code> event schema?"</em> Instead of adding Apache AGE or a separate graph database like Neo4j, Hemou stores the service dependency graph in four PostgreSQL tables inside <code>software_knowledge</code> (migrations <code>0018_service_graph_schema.sql</code> and <code>0019_service_graph_traversal_and_slices.sql</code>) and traverses it via Dapper <code>WITH RECURSIVE</code> SQL in <code>PostgresServiceGraphReadService</code>:</p>
<table>
  <thead>
    <tr><th>Criterion</th><th>Postgres <code>WITH RECURSIVE</code> CTEs (Chosen)</th><th>Apache AGE / External Neo4j (Rejected)</th></tr>
  </thead>
  <tbody>
    <tr><td><strong>Managed Postgres Parity</strong></td><td>Runs on standard PostgreSQL 17 + <code>pgvector</code> with zero extra extensions (compatible with RDS, Cloud SQL, Neon, and local Docker).</td><td>Apache AGE is unavailable on several managed Postgres services; Neo4j adds a second database engine, backup stream, and license review.</td></tr>
    <tr><td><strong>Per-Hop ACL Predicates</strong></td><td>Ordinary SQL joins + GIN array overlap (<code>allowed_principals &amp;&amp; @Principals</code>) execute inside every recursive CTE step.</td><td>Cypher requires re-expressing relational ACL predicates per hop without Postgres GIN array overlap indexing, or syncing ACLs to an external store.</td></tr>
    <tr><td><strong>Operational Footprint</strong></td><td>Zero new containers; fits well inside the 4.8 GB local envelope for graphs of a few thousand nodes and depth &le; 8.</td><td>Additional JVM/DB RAM footprint and cross-store consistency lag on repository syncs or ACL updates.</td></tr>
  </tbody>
</table>
<blockquote><strong>Swappable Storage Seam:</strong> Write operations go through <code>IServiceGraphRepository</code> and all reads go through <code>IServiceGraphReadService</code>, keeping the backing store replaceable without touching Retrieval or Domain logic.</blockquote>
        `,
        codeRefs: [
          "docs/adr/0014-postgres-service-graph-and-graphrag.md",
          "docs/milestones/M010-service-graph-graphrag.md",
          "src/Hemou.Infrastructure/Persistence/Migrations/0018_service_graph_schema.sql",
          "src/Hemou.Infrastructure/Persistence/Migrations/0019_service_graph_traversal_and_slices.sql"
        ]
      },
      {
        heading: "2. Canonical Identity vs. Repository-Owned Assertions & RepositoryGraphSlice",
        bodyHtml: `
<p>A publisher in <code>order-service</code> and consumers in <code>billing-service</code> and <code>notification-worker</code> must meet on the same logical node without letting one repository overwrite or corrupt another's metadata:</p>
<ul>
  <li><strong><code>service_nodes</code> (Canonical Identity Only):</strong> holds <code>id</code>, unique <code>canonical_key</code>, and <code>node_kind</code> (<code>Service</code>, <code>Endpoint</code>, <code>Channel</code>, <code>EventMessage</code>, <code>Schema</code>, <code>DataStore</code>, <code>Repository</code>). Canonical keys (<code>CanonicalNodeKey</code>) preserve meaningful case and version and merge <strong>only</strong> on an identical key or explicit <code>Hemou:CodeKnowledge:Graph:ServiceAliases</code>:
    <ul>
      <li><code>service:{org}/{app}</code> (lowercased slug) and <code>endpoint:http:{org}/{app}:{METHOD} {route}</code> (path params, integers, GUIDs &rarr; <code>{}</code>)</li>
      <li><code>endpoint:grpc:{package.Service}/{Method}</code></li>
      <li><code>channel:{protocol}:{scope}/{address}</code> and <code>event:{protocol}:{scope}/{address}#{MessageName}</code></li>
      <li><code>schema:{namespace}/{Name}@{version}</code> (or <code>unversioned</code>), <code>datastore:{engine}/{name}</code>, <code>unresolved:{kind}:{raw}</code></li>
    </ul>
  </li>
  <li><strong><code>node_assertions</code> &amp; <code>graph_edges</code> (Repository-Owned):</strong> every display name, alias list, metadata blob, provenance (<code>declared</code> &gt; <code>inferred</code> &gt; <code>unresolved</code>), confidence, and <code>EvidenceLocator</code> (<code>repository</code>, <code>commit_sha</code>, <code>evidence_file_path</code>, line range) belongs to a specific <code>repository_id</code> with its own <code>allowed_principals</code> and <code>acl_version</code>. A canonical <code>service_nodes</code> row with zero visible assertions is completely invisible to callers (orphan canonical rows are never garbage-collected and are reused if the key reappears).</li>
  <li><strong><code>RepositoryGraphSlice</code> Write Aggregate (ADR-0014 Deviation):</strong> rather than contending on a shared <code>ServiceNode</code> EF aggregate across repositories, <code>RepositoryGraphSlice</code> models one repository at one commit as the consistency boundary. <code>DapperServiceGraphRepository</code> acquires a transaction-scoped <code>pg_advisory_xact_lock(hashtextextended('graph-slice:' || @RepositoryId::text, 0))</code>, enforces monotonic <code>acl_version</code> (returning <code>SkippedStale</code> for older writes), deletes and replaces only that repository's rows, caps slice edges at <code>MaxEdgesPerSlice</code> (20,000), and marks removed repositories with a tombstone (<code>is_deleted = true</code> in <code>graph_slices</code>) that only a strictly newer <code>acl_version</code> can resurrect.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Domain/SoftwareKnowledge/Graph/CanonicalNodeKey.cs",
          "src/Hemou.Domain/SoftwareKnowledge/Graph/RepositoryGraphSlice.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/DapperServiceGraphRepository.cs"
        ]
      },
      {
        heading: "3. Four Static Extractors & AsyncAPI Host/Port/Vhost Normalization",
        bodyHtml: `
<p><code>RebuildRepositoryGraphSliceCommand</code> runs after every repository or contract sync (including ACL-only updates) and executes four deterministic extractors:</p>
<ol>
  <li><strong><code>AsyncApiGraphExtractor</code>:</strong> parses AsyncAPI 2.x (<code>subscribe</code> = sends, <code>publish</code> = receives) and 3.x (<code>action: send|receive</code>) to emit <code>Publishes</code>/<code>Consumes</code>/<code>UsesPayloadSchema</code> edges across services, channels, events, and payload schemas. Its server normalization preserves distinct brokers and virtual hosts: <code>scope</code> combines <code>host[:port]</code> (lowercasing only the host and discarding any <code>userinfo@</code> credentials) with the case-sensitive AsyncAPI 3 <code>pathname</code>/vhost or AsyncAPI 2 server URL path percent-encoded as <code>%2F{path}</code> (or <code>default</code>). Keeping port and percent-encoded vhost prevents separate brokers or vhosts on the same hostname from collapsing onto one channel or event node.</li>
  <li><strong><code>OpenApiAndHttpGraphExtractor</code>:</strong> extracts <code>OwnsEndpoint</code>, <code>OwnsSchema</code>, and HTTP client <code>Calls</code> edges with normalized route placeholders (<code>{}</code>).</li>
  <li><strong><code>GrpcGraphExtractor</code>:</strong> parses <code>.proto</code> service/RPC definitions and gRPC client/server calls into <code>endpoint:grpc:{package.Service}/{Method}</code> nodes and <code>Calls</code>/<code>OwnsEndpoint</code> edges.</li>
  <li><strong><code>ManifestAndDbGraphExtractor</code>:</strong> extracts service links and datastore dependencies (<code>ReadsWrites</code> over <code>sql</code>/<code>other</code>) from deployment manifests (such as Compose files) and database configurations.</li>
</ol>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/AsyncApiGraphExtractor.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/OpenApiAndHttpGraphExtractor.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/GrpcGraphExtractor.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/ManifestAndDbGraphExtractor.cs"
        ]
      },
      {
        heading: "4. Per-Hop SQL ACLs, Bounded Traversal & GraphRAG Integration",
        bodyHtml: `
<p>Static dependency graphs cross repository boundaries, making post-filtering a critical security vulnerability: if <code>A &rarr; HiddenService &rarr; C</code> is filtered only on final results, or if counts/truncation reflect hidden edges, callers infer that <code>HiddenService</code> exists.</p>
<ul>
  <li><strong>Per-Hop SQL ACLs (Zero Existence Leak):</strong> in <code>PostgresServiceGraphReadService</code>, both the start node and <strong>every recursive step</strong> require all three checks simultaneously: (1) <code>graph_edges.allowed_principals &amp;&amp; @Principals</code>, (2) the owning repository's live <code>code_repositories.allowed_principals &amp;&amp; @Principals</code>, and (3) the target node having at least one authorized assertion (<code>node_assertions</code> + its repository's live ACL). An unauthorized intermediate node stops the walk immediately. Invisible nodes/edges return <code>404 Not Found</code> (<code>X-03</code>).</li>
  <li><strong>Directions &amp; Workload Bounds:</strong> edges store <code>from &rarr; to</code> ("<code>from</code> depends on <code>to</code>"), so <strong>Downstream</strong> follows <code>from &rarr; to</code>, <strong>Upstream</strong> (impact/blast radius) follows <code>to &rarr; from</code>, and <strong>Both</strong> combines them. A visited-ID path array prevents cycles; depth is clamped to <code>MaxTraversalDepth</code> (default <code>4</code>, range <code>1..8</code>); queries enforce <code>MaxExpandedNodes</code> (<code>200</code>), <code>LIMIT MaxExpandedEdges + 1</code> (<code>500</code>), and transaction-local <code>statement_timeout</code> (<code>QueryTimeoutSeconds = 2</code>), returning <code>Truncated = true</code> with <code>TruncationReason</code> (<code>depth</code>, <code>nodes</code>, <code>edges</code>, or <code>timeout</code>).</li>
  <li><strong>Commit-Pinned Edge Evidence:</strong> <code>GET /api/graph/edges/{id}/evidence</code> verifies the edge ACL, live repository ACL, and authorized assertions on <em>both</em> endpoint nodes, then reads the snippet from the immutable snapshot at the edge's own <code>commit_sha</code> (returning <code>stale = true</code> with no snippet if evicted).</li>
  <li><strong>GraphRAG &amp; History Re-Verification:</strong> <code>RuleAndLlmQueryRouter</code> detects <code>RoutingReason.ImpactIntent</code>. <code>IGraphRagExpander</code> (<code>GraphRagExpander</code>) calls <strong>only</strong> <code>IServiceGraphReadService</code> (enforced by <code>BoundedContextIsolationTests</code>), extracts up to <code>MaxSeeds</code> (<code>3</code>) candidate terms, expands only when a single authorized seed resolves (falling back to plain hybrid search if ambiguous/unknown), and fuses up to <code>MaxExpandedChunks</code> (<code>8</code>) edge hits via <strong>rank-only RRF</strong> (<code>k = 60</code>) inside the 4096-token budget. Repository-controlled names never enter the system prompt: <code>RagPromptBuilder</code> isolates them inside a nonce-delimited <code>&lt;untrusted_source&gt;</code> block (<code>service_graph_impact</code>), frames answers strictly as <strong>"potentially affected services within the indexed snapshot visible to you"</strong>, and emits <code>graphSeedNodeId</code> in citation SSE events (stored in <code>message_citations.locator</code> JSONB with no extra migration). On conversation reload or follow-up turns, <code>CompositeCitationAclVerifier</code> verifies chunk IDs first and delegates remaining edge IDs to <code>IServiceGraphReadService.FilterAuthorizedEdgeIdsAsync</code>. The Angular Impact Explorer (<code>/impact</code>, <code>/impact/:nodeId</code>) lazy-loads <strong>Cytoscape.js</strong> (MIT) via <code>ImpactGraphRenderer</code> so initial bundle budgets stay untouched.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/PostgresServiceGraphReadService.cs",
          "src/Hemou.Api/Endpoints/GraphEndpoints.cs",
          "src/Hemou.Application/SoftwareKnowledge/Contracts/IServiceGraphReadService.cs",
          "src/Hemou.Application/Retrieval/IGraphRagExpander.cs",
          "src/Hemou.Infrastructure/Retrieval/GraphRagExpander.cs",
          "src/Hemou.Infrastructure/Retrieval/CompositeCitationAclVerifier.cs",
          "src/Hemou.Application/Conversation/RagPromptBuilder.cs",
          "web/src/app/features/graph/impact-explorer.component.ts",
          "web/src/app/features/graph/impact-graph-renderer.ts"
        ]
      }
    ],
    codeTrace: [
      { path: "docs/adr/0014-postgres-service-graph-and-graphrag.md", role: "ADR 0014 justifying Postgres recursive CTEs, RepositoryGraphSlice, per-hop ACLs, and GraphRAG design" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0018_service_graph_schema.sql", role: "Creates software_knowledge.service_nodes, node_assertions, and graph_edges with GIN ACL indexes" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0019_service_graph_traversal_and_slices.sql", role: "Creates software_knowledge.graph_slices and traversal indexes for bounded CTE walks" },
      { path: "src/Hemou.Domain/SoftwareKnowledge/Graph/RepositoryGraphSlice.cs", role: "Write aggregate enforcing per-repo edge deduplication, self-loop removal, and provenance ranking" },
      { path: "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/DapperServiceGraphRepository.cs", role: "Advisory-locked slice replacement, monotonic acl_version staleness guard, and deletion tombstones" },
      { path: "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/AsyncApiGraphExtractor.cs", role: "Extracts messaging channels, events, payload schemas, and host/port/vhost-normalized canonical keys" },
      { path: "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/PostgresServiceGraphReadService.cs", role: "Bounded, cycle-safe WITH RECURSIVE traversal with per-hop edge/repo/assertion ACL enforcement" },
      { path: "src/Hemou.Infrastructure/Retrieval/GraphRagExpander.cs", role: "Single-seed GraphRAG expansion via IServiceGraphReadService only and rank-only RRF hit generation" },
      { path: "src/Hemou.Infrastructure/Retrieval/CompositeCitationAclVerifier.cs", role: "Re-verifies persisted chunk and graph-edge citations on conversation reload and follow-up turns" },
      { path: "web/src/app/features/graph/impact-graph-renderer.ts", role: "Lazy dynamic import of Cytoscape.js rendering provenance/confidence styles and edge evidence selection" }
    ],
    quiz: [
      {
        id: "m11-q1",
        question: "Why did ADR-0014 implement the service dependency graph with PostgreSQL WITH RECURSIVE CTEs rather than Apache AGE or Neo4j?",
        options: [
          "PostgreSQL cannot run JSONB queries alongside an external graph database",
          "Neo4j forbids storing commit SHAs on edge properties",
          "Apache AGE does not support directed edges between services and schemas",
          "Recursive CTEs run on any managed PostgreSQL without extensions, evaluate relational GIN ACL predicates at every hop, and keep a single database operational footprint"
        ],
        correctIndex: 3,
        explanation: "Per ADR-0014, several managed Postgres services (such as Neon and RDS) do not provide Apache AGE, and Neo4j would introduce a second datastore with separate ACL sync and backups. Recursive CTEs run on standard Postgres 17 with relational GIN array overlap checks (allowed_principals && @Principals) inside every hop.",
        refPath: "docs/adr/0014-postgres-service-graph-and-graphrag.md"
      },
      {
        id: "m11-q2",
        question: "How does AsyncApiGraphExtractor build the channel canonical key scope so two distinct RabbitMQ/Kafka brokers or vhosts on the same host never collapse onto one node?",
        options: [
          "It hashes the entire AsyncAPI YAML file into the channel key",
          "It keeps host[:port] (lowercasing only the host and stripping userinfo@) plus the case-sensitive vhost/pathname percent-encoded as %2F{path} (or default)",
          "It drops ports and lowercases the entire URL including path",
          "It appends the repository GUID to every channel key"
        ],
        correctIndex: 1,
        explanation: "CanonicalNodeKey / AsyncApiGraphExtractor normalizes scope as host[:port] (only host lowercased, userinfo@ stripped) plus the case-sensitive AsyncAPI 3 pathname/vhost or AsyncAPI 2 URL path percent-encoded as %2F{path} (or default), preserving ports and vhosts cleanly.",
        refPath: "docs/adr/0014-postgres-service-graph-and-graphrag.md"
      },
      {
        id: "m11-q3",
        question: "In PostgresServiceGraphReadService, what happens when a caller queries upstream impact for an event whose path goes through a hidden intermediate service node?",
        options: [
          "The hidden node is replaced with '[REDACTED]' so downstream nodes beyond it still appear",
          "The query returns 403 Forbidden naming the hidden service repository",
          "The walk stops at the hidden intermediate node because edge ACL, edge-repo ACL, and target-node assertion ACL are checked at every hop—preventing transitive existence leaks",
          "The walk skips the hidden node and bridges directly to the next visible node"
        ],
        correctIndex: 2,
        explanation: "PostgresServiceGraphReadService enforces edge allowed_principals, live edge-repository allowed_principals, and at least one authorized assertion on the target node inside each recursive CTE step, so nothing behind an unauthorized intermediate node is ever traversed or counted.",
        refPath: "src/Hemou.Infrastructure/SoftwareKnowledge/Graph/PostgresServiceGraphReadService.cs"
      },
      {
        id: "m11-q4",
        question: "How are persisted GraphRAG citations re-verified when a user reloads a saved conversation after repository ACLs change?",
        options: [
          "CompositeCitationAclVerifier checks chunk IDs first and delegates remaining IDs to IServiceGraphReadService.FilterAuthorizedEdgeIdsAsync using edge, repo, and both-endpoint ACLs",
          "Graph citations are stored as plaintext markdown and never re-verified",
          "A nightly background worker deletes all conversations mentioning any repository",
          "Retrieval joins software_knowledge.graph_edges directly inside PostgresChunkAclVerifier"
        ],
        correctIndex: 0,
        explanation: "Graph citations store the edge ID as chunk_id (and graphSeedNodeId in message_citations.locator JSONB). CompositeCitationAclVerifier checks chunks first and calls IServiceGraphReadService.FilterAuthorizedEdgeIdsAsync for remaining IDs, preserving BoundedContextIsolationTests.",
        refPath: "src/Hemou.Infrastructure/Retrieval/CompositeCitationAclVerifier.cs"
      }
    ]
  },

  {
    id: "m12",
    code: "M-12",
    milestone: "M11",
    release: "v1.0.0",
    title: "Production Readiness, Operations, Runbooks & Compliance (M11 v1.0.0)",
    subtitle: "Compose parity, non-root cap-free Caddy, startup & DbUp backup gates, permissive observability, JMeter sizing, SIGKILL chaos, GDPR DSRs (AuditPayloadTombstoned), 8 runbooks, 8 compliance docs & PG-1..PG-8",
    objectives: [
      "Contrast single-VM Production Compose (managed PostgreSQL PITR + TLS) with Local offline parity from identical non-root, read-only, cap_drop: ALL containers including cap-free hemou/caddy.",
      "Trace ProductionConfigStartupValidator, DatabasePreflightChecker, PreMigrationBackupGate, permissive-only observability (zero AGPL Grafana), Apache JMeter sizing limits, and SIGKILL chaos drills.",
      "Explain GDPR DSR Export and 4-part Delete reconciled with the immutable SHA-256 audit hash chain via AuditPayloadTombstoned, plus Admin-only audited Access Review exports.",
      "Navigate all 8 operational runbooks, all 8 ISO 27001 / SOC 2 compliance documents, and the v1.0.0 PG-1..PG-8 sign-off checklist."
    ],
    diagramIds: ["svg-10-prod-topology"],
    screenshots: [
      {
        src: "../screenshots/privacy.png",
        caption: "Lazy-loaded Angular Privacy / Data Subject Requests panel (/privacy) for GDPR Export, Delete, status tracking, and timed export downloads"
      }
    ],
    decisionIds: ["ADR-0015", "X-01", "X-02", "X-07", "X-09"],
    sections: [
      {
        heading: "1. Single-VM Compose Parity, Hardened Containers & Cap-Free Caddy",
        bodyHtml: `
<p>Milestone M11 (<code>v1.0.0</code>, <code>ADR-0015</code>) runs identical digest-pinned application images across two overlays paired with <code>docker-compose.yml</code>:</p>
<ul>
  <li><strong>Local Overlay (<code>docker-compose.local.yml</code>):</strong> containerized PostgreSQL 17 + <code>pgvector</code>, Ollama (<code>3500m</code> cap), Keycloak <code>26.1.4</code>, <code>Mode=Local</code> with explicit double opt-in <code>AllowInsecureOidcMetadataInLocalMode=true</code>, and localhost-bound ports.</li>
  <li><strong>Production Overlay (<code>docker-compose.prod.yml</code>):</strong> connects over private network + TLS (<code>SSL Mode=VerifyFull</code>) to managed PostgreSQL (HA + PITR) and off-host S3-compatible blob storage; enforces HTTPS OIDC metadata, <code>PreMigrationBackupRequired=true</code>, and internal-only observability UIs accessed via SSH tunnel with <code>BrowserToken</code> auth.</li>
  <li><strong>Non-Root, Read-Only, <code>cap_drop: [ALL]</code> + Derived <code>hemou/caddy:1.0.0</code>:</strong> every service sets <code>read_only: true</code>, <code>cap_drop: [ALL]</code>, <code>security_opt: [no-new-privileges:true]</code>, explicit <code>tmpfs</code> mounts (<code>/tmp</code>), and numeric non-root UIDs (<code>1654:1654</code> for API/Mock API, <code>101:101</code> for Nginx web, <code>1000:1000</code> for Caddy). Because upstream <code>caddy:2.9-alpine</code> carries a <code>security.capability</code> file capability (<code>cap_net_bind_service</code>) on <code>/usr/bin/caddy</code>, the Linux kernel refuses <code>exec</code> under <code>cap_drop: [ALL]</code> + <code>no-new-privileges</code> (<code>EPERM</code>). <code>docker/caddy/Dockerfile</code> copies the binary via busybox <code>cp</code> (stripping xattrs) so Caddy runs rootless on unprivileged <code>8080</code>/<code>8443</code> (with host <code>80</code>/<code>443</code> mapped in prod, <code>caddy-volume-init</code> fixing named volume ownership with <code>CHOWN</code>+<code>DAC_READ_SEARCH</code>, and <code>default_sni</code> allowing non-SNI Java/JMeter clients). The API image includes <code>git</code> and mounts writable <code>hemou_code_knowledge_data</code> for Track B workspaces.</li>
</ul>
        `,
        codeRefs: [
          "docs/adr/0015-production-readiness-and-compliance.md",
          "docker-compose.yml",
          "docker-compose.local.yml",
          "docker-compose.prod.yml",
          "docker/caddy/Dockerfile"
        ]
      },
      {
        heading: "2. Startup Validation, DB Preflight, Permissive Observability, JMeter & Chaos",
        bodyHtml: `
<ul>
  <li><strong>Fail-Fast Startup &amp; DbUp Safety Gates:</strong> outside <code>Development</code>, <code>ProductionConfigStartupValidator</code> blocks dev auth gates, <code>RequireHttpsMetadata=false</code> (unless <code>Mode=Local</code> + <code>AllowInsecureOidcMetadataInLocalMode=true</code>), non-HTTPS authorities, wildcard/non-HTTPS CORS, weak/missing DB TLS, known default secrets (<code>change_me</code>, <code>HemouDemoAdmin!2026</code>, etc.), disabled HSTS, and <code>RunMigrationsOnStartup=true</code> without <code>PreMigrationBackupRequired=true</code> outside Local mode. Next, <code>DatabasePreflightChecker</code> verifies PG major version <code>17</code>, <code>pgvector</code> availability, active <code>pg_stat_ssl</code> TLS, and a non-superuser role in Production. Finally, <code>PreMigrationBackupGate</code> blocks pending forward-only DbUp scripts unless <code>pre-migration.marker.json</code> holds a fresh <code>completedAtUtc</code> within <code>PreMigrationBackupMaxAgeMinutes</code> (<code>60</code>).</li>
  <li><strong>Permissive-Only Observability (Zero AGPL Grafana):</strong> <code>docker-compose.yml</code> bundles OpenTelemetry Collector Contrib (Apache-2.0), Prometheus (Apache-2.0), Alertmanager (Apache-2.0), Pushgateway (Apache-2.0) for batch backup/TLS cert-expiry metrics, and .NET Aspire Dashboard (MIT) / Perses definition (Apache-2.0). Eleven alert rules in <code>docker/observability/rules/hemou-alerts.yml</code> (unit-tested with <code>promtool</code>/<code>amtool</code>) cover 99.9% multi-window burn rates (<code>HemouErrorBudgetBurnFast</code> 14.4x / <code>Slow</code> 6x), 5xx, search p95, <code>OpsMetrics</code> outbox/ingestion queues, cert expiry (&lt; 14d), and stale/failed backups (&gt; 26h). <code>CaptureGenAiContent</code> defaults to <code>false</code>, and scrubbing processors redact tokens/headers.</li>
  <li><strong>Apache JMeter Load Plans &amp; Honest Local-vs-Prod Sizing:</strong> <code>tests/Hemou.LoadTests/</code> ships Apache JMeter 5.6.3 (Apache-2.0) plans (<code>search.jmx</code>, <code>chat-ttft.jmx</code>, <code>ingestion.jmx</code>, <code>mixed-500-users.jmx</code>) and is explicitly <strong>not</strong> part of <code>Hemou.slnx</code> (AGPL <code>k6</code> is never bundled). Measured on a 1-vCPU / 4.8 GB Docker VM (<code>docs/capacity-and-sizing.md</code>): <code>search.jmx</code> hit <strong>33 ms p95</strong> (50 threads, document-catalog search, 0% 5xx) and <strong>156 ms p95</strong> at 100 mixed threads (8,811 requests, 0% 5xx); M7 isolated 100k-chunk hybrid retrieval measured <strong>108 ms</strong> c1 / <strong>520 ms</strong> c4 DB-only. Honest gaps: 1-vCPU grounded CPU chat timed out (M7 isolated warm CPU TTFT p95 was <strong>3.52 s</strong>), local ingestion averaged <strong>5.66 docs/min</strong> (&lt; 50 pages/min target), and 500-user / 500k-doc sizing (8 vCPU / 64 GB Managed PG + 8 vCPU / 32 GB App VM + GPU vLLM) remains an unmeasured estimate until staging verification.</li>
  <li><strong>SIGKILL Chaos Drills:</strong> <code>chaos-container-kill.sh</code>/<code>.ps1</code> SIGKILLs the container's host PID (because <code>docker kill</code> suppresses <code>restart: unless-stopped</code>), measuring healthy recovery in <strong>9–11 s</strong> (<code>api</code>), <strong>14 s</strong> (<code>pg</code>), and <strong>19 s</strong> (<code>caddy</code>) with zero lost rows (63 documents, 1,902 valid audit entries).</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Deployment/ProductionConfigStartupValidator.cs",
          "src/Hemou.Infrastructure/Persistence/DatabasePreflightChecker.cs",
          "src/Hemou.Infrastructure/Persistence/PreMigrationBackupGate.cs",
          "docs/observability/metrics-and-alerts.md",
          "docs/capacity-and-sizing.md",
          "tests/Hemou.LoadTests/README.md"
        ]
      },
      {
        heading: "3. GDPR DSRs, AuditPayloadTombstoned & Access Review Exports",
        bodyHtml: `
<p><code>DataSubjectRequest</code> (migration <code>0020_data_subject_requests.sql</code>, schema <code>identity</code>) implements <code>COMP-1</code> behind <code>/api/privacy/data-subject-requests</code> and the Angular <code>/privacy</code> view:</p>
<ul>
  <li><strong>Authorization &amp; Principal Matching:</strong> callers may act only on their own <code>subjectId</code> unless holding <code>Admin</code> (cross-user Admin requests emit <code>DataSubjectRequestActionedV1</code>; non-admins get <code>403</code>). Per Deep Audit <code>DSR-1</code>, <code>DataSubjectPrincipals</code> matches both raw <code>&lt;sub&gt;</code> and <code>user:&lt;sub&gt;</code> across exports and deletes, plus caller/admin <code>SubjectAliases</code> (&ge; 3 chars).</li>
  <li><strong>Export &amp; 4-Part Delete Fan-Out (<code>UserDataDeletionRequestedV1</code>):</strong> Exports build a synchronous JSON bundle downloadable within <code>DsrExportMaxAgeHours</code> (<code>24 h</code>, else <code>410 Gone</code>). Deletes fan out via the M6 outbox to four idempotent consumers:
    <ol>
      <li><strong>Conversation:</strong> deletes <code>conversation.message_feedback</code> and owned <code>conversations</code> (cascading messages/citations).</li>
      <li><strong>Workflow:</strong> deletes non-evidential runs; pseudonymizes actor principals to <code>dsr-erased:&lt;sha256-12&gt;</code> on retained evidential approvals/runs.</li>
      <li><strong>Knowledge + Retrieval (Decision X1 + <code>DSR-2</code>):</strong> atomically redacts <code>IsPersonalData</code> metadata and matching search chunks to <code>[REDACTED]</code>, pseudonymizes actor principals, invalidates the retrieval cache post-commit, and <strong>retains original blobs</strong> under corporate retention policy.</li>
      <li><strong>Audit (<code>AuditDsrDeletionOutboxConsumer.cs</code>):</strong> under <code>ChainAdvisoryLockKey</code>, deletes matching rows in <code>audit.audit_payloads</code> and appends a zero-PII <strong><code>"AuditPayloadTombstoned"</code></strong> entry via <code>AuditEntry.AppendNext(...)</code>—keeping every <code>audit.audit_entries</code> envelope intact so <code>GET /api/audit/verify</code> reports <code>ValidPayloadExpired</code> (chain valid). <code>DsrRetentionWorker</code> (<code>DSR-3</code>) purges finished DSR rows after <code>DsrRecordRetentionDays</code> (<code>365</code>).</li>
    </ol>
  </li>
  <li><strong>ISO 27001 / SOC 2 Access Review (<code>COMP-2</code>):</strong> <code>GenerateAccessReviewReportQuery</code> (<code>GET /api/admin/access-review?format=json|csv</code>) is Admin-only, exports <code>rolePermissionMatrix</code>, <code>principalAclGrants</code>, and <code>observedPrincipals</code>, and appends <code>AccessReviewExported</code> to the audit chain.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Persistence/Migrations/0020_data_subject_requests.sql",
          "src/Hemou.Domain/Identity/DataSubjectRequest.cs",
          "src/Hemou.Api/Endpoints/PrivacyEndpoints.cs",
          "src/Hemou.Infrastructure/Audit/AuditDsrDeletionOutboxConsumer.cs",
          "src/Hemou.Application/Admin/Queries/GenerateAccessReviewReportQuery.cs"
        ]
      },
      {
        heading: "4. Complete Operations Runbook Pack (8), Compliance Pack (8) & v1.0.0 PG-1..PG-8",
        bodyHtml: `
<h4>All 8 Operational Runbooks (<code>docs/runbooks/</code>)</h4>
<table>
  <thead>
    <tr><th>Runbook</th><th>Operational Scope &amp; Key Commands / Mechanics</th></tr>
  </thead>
  <tbody>
    <tr><td><code>docs/runbooks/deploy.md</code></td><td>Production deploy sequence: run <code>pre-migration-backup.sh</code>, pull digest-pinned images, start <code>docker-compose.yml</code> + <code>docker-compose.prod.yml</code>, verify <code>/api/health</code> via Caddy; includes 2-file local offline deploy.</td></tr>
    <tr><td><code>docs/runbooks/rollback.md</code></td><td>Forward-only DbUp policy: roll back app containers via <code>HEMOU_IMAGE_TAG</code> + git-tag digests, or stop <code>api</code> and restore managed PG PITR / <code>pre-migration-*.pg.dump</code> verified with <code>prod-pitr-verify.sh</code>.</td></tr>
    <tr><td><code>docs/runbooks/backup-restore.md</code></td><td>Local <code>backup-local.sh</code> (<code>pg_dump -Fc</code>, <code>blobs.tar.gz</code>, <code>blobs.manifest</code>, Pushgateway metrics) + <code>restore-verify-local.sh</code>; Production PITR verification, <code>rclone</code> off-host sync (<code>blob-offhost-sync.sh</code>), and Npgsql-to-<code>PG*</code> pre-migration backup gate.</td></tr>
    <tr><td><code>docs/runbooks/dr-drill.md</code></td><td>Targets RPO &le; 15 min (PITR) &amp; RTO &le; 2 h (<code>bootstrap-archive.sh</code> + <code>reprovision-vm.sh</code>), documents single-VM SPOF vs 99.9% budget, and logs the 2026-12-02 local restore + SIGKILL chaos drill evidence.</td></tr>
    <tr><td><code>docs/runbooks/model-swap.md</code></td><td>Switches <code>Hemou:Ai:HostingMode</code> (<code>Ollama</code> | <code>Vllm</code> | <code>Hosted</code>) via <code>.env</code> + <code>up -d --no-deps api</code> without image rebuilds; warns never to change embedding dimensions without re-indexing.</td></tr>
    <tr><td><code>docs/runbooks/secret-rotation.md</code></td><td>Zero-vault rotation via <code>.env</code> (<code>chmod 600</code>): dual-password DB rotation preserving <code>SSL Mode=VerifyFull</code>, AI/S3 keys, 32-byte hex <code>HEMOU_ASPIRE_BROWSER_TOKEN</code>, and automatic OIDC JWKS rotation.</td></tr>
    <tr><td><code>docs/runbooks/tls-certificates.md</code></td><td>Caddy TLS 1.2/1.3 + HSTS (<code>max-age=31536000; includeSubDomains</code>) for <code>Acme</code> mode (host 80/443 &rarr; rootless 8080/8443) and <code>Mounted</code> mode (<code>tls.crt</code>/<code>tls.key</code>), plus <code>cert-expiry-check.sh</code> (&lt; 14d alert).</td></tr>
    <tr><td><code>docs/runbooks/observability.md</code></td><td>Starts <code>--profile observability</code> locally or in prod (internal ports only), accesses Aspire/Prometheus/Alertmanager via SSH port-forward (<code>18888</code>/<code>9090</code>/<code>9093</code>), and validates rules via <code>test-alert-rules.sh</code>.</td></tr>
  </tbody>
</table>
<h4>All 8 Compliance Documents (<code>docs/compliance/</code>)</h4>
<table>
  <thead>
    <tr><th>Compliance Doc</th><th>ISO 27001 / SOC 2 Controls &amp; Procedure Summary</th></tr>
  </thead>
  <tbody>
    <tr><td><code>docs/compliance/access-review.md</code></td><td><code>A.5.15</code>/<code>A.5.18</code>/<code>A.8.2</code>/<code>A.8.3</code> &amp; <code>CC6.1</code>–<code>CC6.3</code>: quarterly Admin-only <code>GET /api/admin/access-review</code> export (<code>rolePermissionMatrix</code>, <code>principalAclGrants</code>, <code>observedPrincipals</code>) reconciled with Keycloak and audited via <code>AccessReviewExported</code>.</td></tr>
    <tr><td><code>docs/compliance/change-management.md</code></td><td><code>A.8.32</code>/<code>A.8.25</code>/<code>A.8.29</code> &amp; <code>CC8.1</code>: PR + peer review, CI gates (<code>-warnaserror</code>, Architecture/Security tests, <code>gitleaks</code>, permissive licenses), annotated tags, and forward-only DbUp + pre-migration backup gate.</td></tr>
    <tr><td><code>docs/compliance/data-retention-policy.md</code></td><td><code>A.5.33</code>/<code>A.5.34</code>/<code>A.8.10</code> &amp; <code>C1.2</code>/<code>P4.2</code>/<code>P4.3</code>: indefinite immutable <code>audit_entries</code>, 90d <code>audit_payloads</code>, 365d <code>DsrRetentionWorker</code>, active/GC blob retention, atomic X1 metadata redaction, 30d backups, and tombstone chain verification.</td></tr>
    <tr><td><code>docs/compliance/data-subject-requests.md</code></td><td><code>COMP-1</code> operational guide: <code>/api/privacy/data-subject-requests</code> contract, 24 h export download window, 4-consumer async deletion + <code>AuditPayloadTombstoned</code>, 30-day GDPR Art. 12(3) SLA, and DLQ/chain monitoring.</td></tr>
    <tr><td><code>docs/compliance/evidence-collection.md</code></td><td><code>A.5.33</code>/<code>A.8.15</code>/<code>A.8.32</code> &amp; <code>CC7.2</code>/<code>CC8.1</code>/<code>A1.3</code>: recurring evidence inventory mapping CI logs, release digests, monthly/incident audit exports, quarterly access reviews &amp; restore tests, semi-annual DR drills, and weekly vuln scans.</td></tr>
    <tr><td><code>docs/compliance/incident-response.md</code></td><td><code>A.5.24</code>–<code>A.5.28</code>/<code>A.5.30</code> &amp; <code>CC7.4</code>/<code>CC7.5</code>: Detect (Alertmanager/audit) &rarr; Triage (P1–P3 in Aspire/Perses) &rarr; Contain (Keycloak/secrets/model-swap/TLS) &rarr; Recover (rollback/PITR) &rarr; Mandatory <code>/api/audit/verify</code> + export &rarr; 5-day post-mortem.</td></tr>
    <tr><td><code>docs/compliance/vulnerability-management.md</code></td><td><code>A.8.8</code> &amp; <code>CC7.1</code>: weekly Dependabot, <code>dotnet list package --vulnerable</code>, <code>npm audit --omit=dev</code>, per-PR <code>gitleaks</code>, pinned digests; SLAs of 24–48 h (Critical), 7 d (High), 30 d (Medium), 90 d (Low).</td></tr>
    <tr><td><code>docs/compliance/records/backup-restore-test-template.md</code></td><td>Standardized sign-off record capturing RPO (&le; 15 min) / RTO (&le; 2 h), clean DB/blob restore checksums, <code>/healthz</code>/<code>/readyz</code>, <code>GET /api/audit/verify</code>, and cited chat smoke verification.</td></tr>
  </tbody>
</table>
<blockquote><strong><code>v1.0.0</code> Sign-Off (<code>docs/v1.0.0-signoff.md</code>, <code>PG-1</code>–<code>PG-8</code>):</strong> <code>PG-1</code>–<code>PG-4</code>, <code>PG-6</code>, and <code>PG-8</code> are Done at M11 convergence; <code>PG-5</code> (milestone git tags <code>v0.2.0</code>–<code>v1.0.0</code> &amp; GitHub Releases) and <code>PG-7</code> (enabling GitHub repository-level secret scanning alongside CI <code>gitleaks</code>) are explicitly marked release-time actions pending push.</blockquote>
        `,
        codeRefs: [
          "docs/v1.0.0-signoff.md",
          "docs/runbooks/deploy.md",
          "docs/runbooks/rollback.md",
          "docs/runbooks/backup-restore.md",
          "docs/runbooks/dr-drill.md",
          "docs/runbooks/model-swap.md",
          "docs/runbooks/secret-rotation.md",
          "docs/runbooks/tls-certificates.md",
          "docs/runbooks/observability.md",
          "docs/compliance/access-review.md",
          "docs/compliance/change-management.md",
          "docs/compliance/data-retention-policy.md",
          "docs/compliance/data-subject-requests.md",
          "docs/compliance/evidence-collection.md",
          "docs/compliance/incident-response.md",
          "docs/compliance/vulnerability-management.md",
          "docs/compliance/records/backup-restore-test-template.md"
        ]
      }
    ],
    codeTrace: [
      { path: "docs/adr/0015-production-readiness-and-compliance.md", role: "ADR 0015 governing Compose parity, rootless Caddy, permissive observability, and DSR/audit reconciliation" },
      { path: "docker/caddy/Dockerfile", role: "Derived hemou/caddy:1.0.0 stripping cap_net_bind_service xattr so Caddy runs rootless on 8080/8443 under cap_drop: ALL" },
      { path: "docker-compose.prod.yml", role: "Production single-VM overlay enforcing managed PG TLS, pre-migration backup gate, and internal-only observability" },
      { path: "src/Hemou.Infrastructure/Deployment/ProductionConfigStartupValidator.cs", role: "Fail-fast startup validator blocking dev gates, weak secrets, wildcard CORS, and unbacked migrations" },
      { path: "src/Hemou.Infrastructure/Persistence/DatabasePreflightChecker.cs", role: "Verifies PostgreSQL 17, pgvector, live pg_stat_ssl TLS, and non-superuser role in Production" },
      { path: "src/Hemou.Infrastructure/Persistence/PreMigrationBackupGate.cs", role: "Blocks pending DbUp scripts unless pre-migration.marker.json is present and fresh" },
      { path: "src/Hemou.Infrastructure/Audit/AuditDsrDeletionOutboxConsumer.cs", role: "Deletes matching audit_payloads and appends zero-PII AuditPayloadTombstoned keeping hash chain valid" },
      { path: "src/Hemou.Application/Admin/Queries/GenerateAccessReviewReportQuery.cs", role: "Admin-only ISO 27001 / SOC 2 access review snapshot query audited as AccessReviewExported" },
      { path: "docs/capacity-and-sizing.md", role: "Separates measured 1-vCPU/4.8 GB JMeter & SIGKILL chaos drills from unmeasured 500-user sizing estimates" },
      { path: "docs/v1.0.0-signoff.md", role: "PG-1..PG-8 portfolio sign-off checklist and AC-M11-1..AC-M11-7 verification evidence" }
    ],
    quiz: [
      {
        id: "m12-q1",
        question: "Why does docker/caddy/Dockerfile copy /usr/bin/caddy inside a derived hemou/caddy:1.0.0 image instead of running upstream caddy:2.9-alpine directly with cap_drop: [ALL]?",
        options: [
          "Upstream caddy:2.9-alpine is licensed under AGPL-3.0 until recompiled",
          "Copying the binary embeds the ACME TLS private keys into the image layer",
          "Caddy 2.9 refuses to load Caddyfile snippets unless owned by UID 1654",
          "Upstream /usr/bin/caddy carries a cap_net_bind_service file capability xattr, causing EPERM under cap_drop: [ALL] + no-new-privileges; copying via busybox cp strips the xattr so Caddy runs rootless on 8080/8443"
        ],
        correctIndex: 3,
        explanation: "With cap_drop: [ALL] and no-new-privileges:true, the Linux kernel refuses to exec a binary carrying security.capability file capabilities (EPERM). docker/caddy/Dockerfile re-copies /usr/bin/caddy using busybox cp (which drops xattrs) so UID 1000:1000 listens on unprivileged 8080/8443.",
        refPath: "docker/caddy/Dockerfile"
      },
      {
        id: "m12-q2",
        question: "How does AuditDsrDeletionOutboxConsumer reconcile a GDPR DSR Delete request with Hemou's immutable SHA-256 hash-chained audit log?",
        options: [
          "It drops the BEFORE UPDATE OR DELETE trigger temporarily to delete audit.audit_entries rows",
          "It deletes matching rows only in audit.audit_payloads and appends an AuditPayloadTombstoned entry under ChainAdvisoryLockKey, leaving audit_entries envelopes and the hash chain intact",
          "It replaces the entire audit_entries table with a fresh genesis hash after each erasure",
          "It leaves all personal audit payloads untouched for 365 days regardless of DSR deletion"
        ],
        correctIndex: 1,
        explanation: "Per ADR-0015 and AuditDsrDeletionOutboxConsumer.cs, audit.audit_entries envelopes are never deleted. Under pg_advisory_xact_lock, matching audit_payloads rows are deleted and a zero-PII AuditPayloadTombstoned entry is appended so GET /api/audit/verify reports ValidPayloadExpired.",
        refPath: "src/Hemou.Infrastructure/Audit/AuditDsrDeletionOutboxConsumer.cs"
      },
      {
        id: "m12-q3",
        question: "Why did the M11 chaos scripts (scripts/ops/chaos-container-kill.sh / .ps1) SIGKILL the container's host PID instead of running `docker kill`?",
        options: [
          "docker kill cannot send signals to containers with read_only: true",
          "docker kill deletes named Docker volumes before restarting",
          "docker kill sets a manual-stop state that suppresses Docker's restart: unless-stopped policy, whereas SIGKILLing the host PID simulates a real crash so auto-restart triggers",
          "Only rootless Podman supports docker kill"
        ],
        correctIndex: 2,
        explanation: "As documented in CHANGELOG.md and docs/capacity-and-sizing.md, `docker kill` marks a container as manually stopped and prevents `restart: unless-stopped` from restarting it; SIGKILLing the host PID exercises true crash recovery (API 9–11s, PG 14s, Caddy 19s).",
        refPath: "docs/capacity-and-sizing.md"
      },
      {
        id: "m12-q4",
        question: "Which tool is bundled in tests/Hemou.LoadTests/ for medium-scale load testing, and why is it absent from Hemou.slnx?",
        options: [
          "Apache JMeter (Apache-2.0) .jmx test plans, kept in tests/Hemou.LoadTests/ outside Hemou.slnx because it is a JMeter/container harness rather than a .NET project (and AGPL tools like k6/Grafana are never bundled)",
          "k6 (AGPLv3), excluded from Hemou.slnx because it is written in Go",
          "NBomber (Commercial), excluded until a production license is purchased",
          "Locust (MIT), excluded because Python is not installed in CI"
        ],
        correctIndex: 0,
        explanation: "Hemou bundles Apache JMeter 5.6.3 (Apache-2.0) test plans (search.jmx, chat-ttft.jmx, ingestion.jmx, mixed-500-users.jmx) in tests/Hemou.LoadTests/ outside Hemou.slnx, honoring the permissive-only licensing rule (never bundling AGPL k6 or Grafana).",
        refPath: "tests/Hemou.LoadTests/README.md"
      }
    ]
  },

  {
    id: "m13",
    code: "M-13",
    milestone: "M12",
    release: "v1.1.0",
    title: "External AI Ingestion Providers & Egress Governance (M12 v1.1.0)",
    subtitle: "DataClassification & default-deny egress, reference-only ISecretResolver, per-stage IngestionAiProviderRouter, VerifiedLocalAiProviderPolicy, PII redaction, SSRF ConnectCallback & hardening commits 0386405/24c9149/0cedd35",
    objectives: [
      "Evaluate ExternalAiEgressPolicy across DataClassification (Public/Internal/Confidential/Restricted) and default-deny allow_external_ai_egress.",
      "Explain reference-only secret resolution (env:/file: -> RedactedSecret), migration 0021 legacy secret_ref clearing, and zero-plaintext logging/auditing.",
      "Trace IngestionAiProviderRouter per-stage routing (Embedding, Extraction, Ocr), VerifiedLocalAiProviderPolicy, dimension-mismatch guards, always-on ExternalEgressPiiRedactor, and durable pre/post-egress outbox auditing.",
      "Analyze SSRF/DNS-rebinding defense (ConnectCallback + AllowAutoRedirect=false + test-connection probe) and the 3 final M12 hardening commits (0386405, 24c9149, 0cedd35)."
    ],
    diagramIds: ["svg-11-m12-egress"],
    screenshots: [],
    decisionIds: ["ADR-0016", "X-04", "X-09"],
    sections: [
      {
        heading: "1. Source DataClassification, Default-Deny Egress & Reference-Only Secrets",
        bodyHtml: `
<p>Milestone M12 (<code>v1.1.0</code>, <code>ADR-0016</code>, feature baseline verified at commit <code>0cedd35</code>) lets administrators bind external API-key AI providers per index profile and ingestion stage while preserving air-gapped Ollama as the safe default:</p>
<ul>
  <li><strong>Data Classification &amp; Default-Deny Egress (D1):</strong> migration <code>0021_external_ai_ingestion_providers.sql</code> adds <code>data_classification</code> (<code>Public</code> | <code>Internal</code> | <code>Confidential</code> | <code>Restricted</code>; default <code>Internal</code>), <code>allow_external_ai_egress</code> (default <code>false</code>), and <code>pii_redaction_before_external</code> (default <code>true</code>) to <code>hemou_meta.admin_sources</code>. <code>ExternalAiEgressPolicy</code> permits external egress <strong>only</strong> when <code>allow_external_ai_egress = true</code> <strong>AND</strong> <code>data_classification</code> is <code>Public</code> or <code>Internal</code>. Attempting to enable external egress on <code>Confidential</code> or <code>Restricted</code> sources is rejected with <code>400 admin.egress_not_allowed_for_classification</code> in both the API and Admin UI.</li>
  <li><strong>Reference-Only <code>ISecretResolver</code> (D2):</strong> <code>SecretReferenceResolver</code> resolves <code>env:NAME</code> or <code>file:NAME</code> (rooted under <code>Hemou:Secrets:Directory</code> with path-traversal and symlink-escape rejection) into a <code>RedactedSecret</code> whose <code>ToString()</code> always returns <code>"***"</code>. Missing/invalid references throw <code>SecretResolutionException</code> without ever surfacing secret values. Both PostgreSQL CHECK constraints and API validators enforce <code>^(env|file):[A-Za-z0-9_.\\-/]{1,120}$</code> (no <code>..</code>). During upgrade, migration <code>0021</code> explicitly clears (<code>SET secret_ref = NULL</code>) any pre-existing non-conforming <code>secret_ref</code> rather than auto-prefixing raw keys—operators must re-bind those rows and rotate any legacy keys.</li>
</ul>
        `,
        codeRefs: [
          "docs/adr/0016-external-ai-ingestion-providers-and-egress-policy.md",
          "src/Hemou.Infrastructure/Persistence/Migrations/0021_external_ai_ingestion_providers.sql",
          "src/Hemou.Application/Security/ExternalAiEgressPolicy.cs",
          "src/Hemou.Application/Security/ISecretResolver.cs",
          "src/Hemou.Application/Security/RedactedSecret.cs",
          "src/Hemou.Infrastructure/Security/SecretReferenceResolver.cs"
        ]
      },
      {
        heading: "2. Per-Stage IngestionAiProviderRouter, Verified Local Policy & Dimension Guards",
        bodyHtml: `
<p><code>hemou_meta.admin_index_profiles</code> adds nullable <code>embedding_provider_id</code>, <code>extraction_provider_id</code>, and <code>ocr_provider_id</code> FKs (<code>ON DELETE RESTRICT</code>). <code>IngestionAiProviderRouter</code> routes <strong>only ingestion stages</strong> (<code>Embedding</code>, <code>Extraction</code>, <code>Ocr</code>) through per-provider Polly v8 resilience pipelines (<code>ExternalProviderPipelineCache</code> keyed by provider ID + config fingerprint), leaving interactive chat/RAG answering on the global chat provider:</p>
<ul>
  <li><strong><code>IVerifiedLocalAiProviderPolicy</code> (Anti-Bypass):</strong> a provider qualifies as verified local <strong>only</strong> when its kind is <code>Ollama</code> (embedding/chat) or <code>TesseractHttp</code> (OCR) <strong>AND</strong> its endpoint host is <code>localhost</code>, a loopback IP, or in <code>Hemou:ExternalAi:TrustedLocalHosts</code> (default <code>["ollama", "hemou-ollama", "ocr", "hemou-ocr"]</code>). In <code>IngestionAiProviderRouter.NormalizeEgressProvider</code>, any bound provider with <code>is_external = false</code> pointing to a non-local host is promoted to <code>IsExternal = true</code> at runtime so a misconfigured or spoofed <code>is_external = false</code> flag can never bypass egress policy, SSRF validation, or PII redaction.</li>
  <li><strong>Embedding Dimension-Mismatch Guard:</strong> when egress is denied, Extraction and OCR may fall back only to a verified-local global client (<code>FallbackLocal</code>). Embedding <strong>never</strong> falls back across providers with differing <code>embedding_dimensions</code>—prevented at binding time (<code>admin.embedding_dimension_mismatch</code>), in <code>ExternalAiEgressPolicy</code> (<code>{denialReason};embedding_dimension_mismatch</code>), and at runtime (<code>EmbeddingDimensionMismatchException</code> / wire protocol check).</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Ai/IngestionAiProviderRouter.cs",
          "src/Hemou.Application/Security/IVerifiedLocalAiProviderPolicy.cs",
          "src/Hemou.Infrastructure/Security/VerifiedLocalAiProviderPolicy.cs",
          "src/Hemou.Infrastructure/Ai/OpenAiWireProtocol.cs"
        ]
      },
      {
        heading: "3. Always-On PII Redaction & Durable Pre/Post-Egress Outbox Auditing",
        bodyHtml: `
<ul>
  <li><strong><code>ExternalEgressPiiRedactor</code> (Always-On):</strong> independent of <code>Hemou:Audit:EnablePiiRedaction</code>, masks JWTs, <code>Bearer</code> tokens, provider API keys (<code>sk-</code>, GitHub, Slack, AWS <code>AKIA</code>), secret assignments, emails, Luhn-valid card numbers, SSNs/labeled national IDs, phones, IPv4/IPv6, plus <code>Hemou:Audit:PiiPatterns</code> in every external embedding input and text extraction message (failing closed on 200 ms regex timeout or non-text message content). Because raw OCR page images cannot be text-redacted, external OCR egress is refused (<code>pii_redaction_requires_local_ocr</code>) whenever <code>pii_redaction_before_external = true</code>—falling back to verified-local OCR or failing closed (<code>Denied</code>).</li>
  <li><strong>Durable Pre-Egress &amp; Post-Egress Audit (<code>ExternalAiIngestionAuditedV1</code>):</strong> <code>RoutedEmbeddingGenerator</code>, <code>RoutedChatClient</code>, and <code>RoutedOcrService</code> call <code>ScopedIntegrationEventOutbox.PersistImmediateAsync</code> and never swallow persistence errors. For permitted external calls, an <code>Allowed</code> record is durably inserted into <code>hemou_meta.outbox_messages</code> <strong>before</strong> the HTTP request is sent (if insert fails, no HTTP call occurs); after completion/error, a <code>Succeeded</code> or <code>Failed</code> record with token counts and latency is inserted. Denied and fallback decisions are persisted before returning.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Security/ExternalEgressPiiRedactor.cs",
          "src/Hemou.Infrastructure/Ai/RoutedEmbeddingGenerator.cs",
          "src/Hemou.Application/Audit/Contracts/ExternalAiIngestionAuditedV1.cs"
        ]
      },
      {
        heading: "4. SSRF/DNS-Rebinding Defense, Safe Probe & Final 3 Hardening Commits (0386405 -> 0cedd35)",
        bodyHtml: `
<p>Admin-supplied endpoints are untrusted network targets. <code>ExternalEndpointValidator</code> requires <code>https</code> scheme outside Development, rejects userinfo/fragments, checks optional <code>AllowedHosts</code>, and blocks loopback, RFC 1918, link-local metadata (<code>169.254.0.0/16</code>), CGNAT (<code>100.64.0.0/10</code>), <code>0.0.0.0/8</code>, <code>::1</code>, <code>fc00::/7</code>, <code>fe80::/10</code>, and IPv4-mapped IPv6 addresses. Named <code>HttpClient "HemouExternalAi"</code> (<code>ExternalAiHttpClientFactory</code>) uses <code>SocketsHttpHandler.ConnectCallback</code> to re-validate every DNS-resolved IP at TCP connect time (preventing DNS rebinding) with <code>AllowAutoRedirect = false</code>. <code>POST /api/admin/ai-providers/{id}/test-connection</code> runs a minimal probe returning fixed enum-like error codes (<code>secret_unresolved</code>, <code>endpoint_blocked</code>, <code>unauthorized</code>, <code>rate_limited</code>, <code>upstream_error</code>, <code>timeout</code>, <code>dimension_mismatch</code>) with zero raw body or key echo.</p>
<h4>Three Final M12 Hardening Commits (Verified at <code>0cedd35</code>)</h4>
<table>
  <thead>
    <tr><th>Commit</th><th>Gap Closed</th><th>Hardening Implementation</th></tr>
  </thead>
  <tbody>
    <tr><td><code>0386405</code></td><td>Unbound ingestion stages falling back to an external global OpenAI/Azure/remote-Ollama/OCR client could bypass <code>"HemouExternalAi"</code> SSRF checks.</td><td><code>IngestionAiProviderRouter</code> validates the global endpoint via <code>ExternalEndpointValidator</code> (failing closed + auditing <code>external_endpoint_invalid</code>), rebuilds permitted global external clients over <code>"HemouExternalAi"</code>, and fails closed on missing context (<code>ingestion_context_missing</code>). Copilot SDK chat remains SDK-bridged.</td></tr>
    <tr><td><code>24c9149</code></td><td>Chunked responses or missing <code>Content-Length</code>—and consumers like <code>OllamaApiClient</code> reading streams directly—could bypass <code>MaxResponseBytes</code> or surface raw <code>OllamaException</code> bodies.</td><td>Added <code>BoundedHttpContent</code> inside <code>ExternalAiGuardHandler</code> (wrapping all external response streams with <code>BoundedReadStream</code>), enforced <code>BoundedResponseReader.ReadErrorPrefixAsync</code> (<code>min(64 KiB, MaxResponseBytes)</code>), and wrapped external Ollama clients in <code>SanitizingOllamaClient</code> to sanitize <code>OllamaException</code> (HTTP 400 bodies and <code>ResponseError</code> stream lines).</td></tr>
    <tr><td><code>0cedd35</code></td><td><code>OllamaSharp</code>'s <code>EnsureSuccessStatusCode()</code> embeds the upstream-controlled HTTP <code>ReasonPhrase</code> inside <code>HttpRequestException.Message</code> on non-400 errors.</td><td><code>SanitizingOllamaClient</code> catches <code>HttpRequestException</code> and rethrows a sanitized exception containing only the numeric status code (<code>HTTP {(int?)ex.StatusCode ?? 0}</code>) scrubbed via <code>UpstreamErrorSanitizer.Scrub</code>.</td></tr>
  </tbody>
</table>
        `,
        codeRefs: [
          "src/Hemou.Application/Security/IExternalEndpointValidator.cs",
          "src/Hemou.Infrastructure/Security/ExternalEndpointValidator.cs",
          "src/Hemou.Infrastructure/Security/ExternalAiHttpClientFactory.cs",
          "src/Hemou.Infrastructure/Security/ExternalAiGuardHandler.cs",
          "src/Hemou.Infrastructure/Security/BoundedHttpContent.cs",
          "src/Hemou.Infrastructure/Security/BoundedResponseReader.cs",
          "src/Hemou.Infrastructure/Ai/SanitizingOllamaClient.cs",
          "src/Hemou.Infrastructure/Security/UpstreamErrorSanitizer.cs",
          "tests/Hemou.Security.Tests/ExternalAiSecurityTests.cs",
          "tests/Hemou.Infrastructure.Tests/ExternalAiIngestionRoutingTests.cs"
        ]
      }
    ],
    codeTrace: [
      { path: "docs/adr/0016-external-ai-ingestion-providers-and-egress-policy.md", role: "ADR 0016 specifying D1-D4 egress policy, secret refs, PII redaction, and SSRF hardening" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0021_external_ai_ingestion_providers.sql", role: "Adds source classification/egress columns, provider caps/secret_ref CHECK (clearing legacy non-refs), and stage FKs" },
      { path: "src/Hemou.Application/Security/ExternalAiEgressPolicy.cs", role: "Enforces default-deny egress, Public/Internal-only gate, and embedding dimension-mismatch denial" },
      { path: "src/Hemou.Infrastructure/Security/SecretReferenceResolver.cs", role: "Resolves env:/file: references with traversal/symlink guards into RedactedSecret" },
      { path: "src/Hemou.Infrastructure/Ai/IngestionAiProviderRouter.cs", role: "Per-stage routing, VerifiedLocalAiProviderPolicy normalization, and commit 0386405 global external SSRF routing" },
      { path: "src/Hemou.Infrastructure/Security/ExternalEgressPiiRedactor.cs", role: "Always-on regex/Luhn PII & credential redactor failing closed on regex timeout" },
      { path: "src/Hemou.Infrastructure/Security/ExternalAiHttpClientFactory.cs", role: "SocketsHttpHandler ConnectCallback IP re-validation and AllowAutoRedirect=false against DNS rebinding" },
      { path: "src/Hemou.Infrastructure/Security/ExternalAiGuardHandler.cs", role: "Blocks 3xx redirects, checks Content-Length, and wraps responses in BoundedHttpContent (commit 24c9149)" },
      { path: "src/Hemou.Infrastructure/Security/BoundedHttpContent.cs", role: "Forces every response consumer (including OllamaSharp) through BoundedReadStream" },
      { path: "src/Hemou.Infrastructure/Security/BoundedResponseReader.cs", role: "Enforces MaxResponseBytes on streamed reads and min(64 KiB, MaxResponseBytes) on error prefixes" },
      { path: "src/Hemou.Infrastructure/Ai/SanitizingOllamaClient.cs", role: "Sanitizes OllamaException (24c9149) and HttpRequestException ReasonPhrase (0cedd35) with credential scrubbing" }
    ],
    quiz: [
      {
        id: "m13-q1",
        question: "Under ExternalAiEgressPolicy and migration 0021, when is an ingestion stage permitted to send data to an external AI provider, and how are legacy non-conforming secret_ref rows handled on upgrade?",
        options: [
          "Any source may egress if allow_external_ai_egress is true; migration 0021 automatically prefixes raw keys with env:",
          "All sources default to allow_external_ai_egress = true for Extraction only",
          "Confidential sources may egress if pii_redaction_before_external is true; migration 0021 encrypts raw keys with DataProtection",
          "Only when allow_external_ai_egress = true AND data_classification is Public or Internal; migration 0021 clears (SET secret_ref = NULL) any non-conforming secret_ref before adding the CHECK constraint"
        ],
        correctIndex: 3,
        explanation: "ExternalAiEgressPolicy allows external egress only when allow_external_ai_egress = true and DataClassification is Public or Internal (Confidential/Restricted are blocked with 400). Migration 0021 sets non-conforming secret_ref values to NULL so operators must bind valid env:/file: references and rotate any previously stored keys.",
        refPath: "src/Hemou.Infrastructure/Persistence/Migrations/0021_external_ai_ingestion_providers.sql"
      },
      {
        id: "m13-q2",
        question: "Why does IngestionAiProviderRouter refuse external OCR egress when pii_redaction_before_external is true, and what happens if a bound provider sets is_external = false on a non-local host?",
        options: [
          "External OCR runs OCR first and redacts the image afterwards; is_external = false skips all checks",
          "Raw OCR page images cannot be text-redacted so external OCR is refused (pii_redaction_requires_local_ocr -> FallbackLocal or Denied); NormalizeEgressProvider promotes any non-verified-local provider to IsExternal = true",
          "External OCR only accepts markdown files; non-local is_external = false providers fall back to chat",
          "PII redaction applies only to Embedding and never affects OCR or Extraction"
        ],
        correctIndex: 1,
        explanation: "Raw page images cannot be redacted by ExternalEgressPiiRedactor, so external OCR requires disabling pii_redaction_before_external on the source (otherwise it falls back to verified-local OCR or fails closed). Additionally, NormalizeEgressProvider treats any provider not passing VerifiedLocalAiProviderPolicy as external regardless of its stored is_external flag.",
        refPath: "src/Hemou.Infrastructure/Ai/IngestionAiProviderRouter.cs"
      },
      {
        id: "m13-q3",
        question: "What specific security gap did commit 0386405 close in IngestionAiProviderRouter?",
        options: [
          "It added SHA-256 checksums to the GitHub Actions gitleaks step",
          "It allowed HTTP redirects to follow Azure OpenAI regional failovers",
          "It ensured permitted global external ingestion clients (when no stage provider is bound) are validated by ExternalEndpointValidator and rebuilt over the SSRF-protected HemouExternalAi HttpClient rather than using the unguarded global client",
          "It moved chat/RAG answering from the global provider to per-profile external providers"
        ],
        correctIndex: 2,
        explanation: "Commit 0386405 closed the gap where an unbound stage using a global external provider (OpenAI, AzureOpenAI, or remote Ollama/OCR) bypassed the HemouExternalAi SSRF/ConnectCallback client. The router now validates the endpoint (auditing external_endpoint_invalid on failure) and rebuilds the client over HemouExternalAi.",
        refPath: "src/Hemou.Infrastructure/Ai/IngestionAiProviderRouter.cs"
      },
      {
        id: "m13-q4",
        question: "Together, what do commits 24c9149 and 0cedd35 enforce at the external HTTP response and Ollama client boundaries?",
        options: [
          "24c9149 wraps external responses in BoundedHttpContent + BoundedResponseReader (bounding chunked/OllamaSharp reads) and SanitizingOllamaClient for OllamaException; 0cedd35 also strips upstream ReasonPhrase from HttpRequestException",
          "They disable MaxResponseBytes for streaming chat responses to prevent truncation",
          "They allow OllamaApiClient to parse raw 400 JSON error bodies into ProblemDetails",
          "They replace SocketsHttpHandler.ConnectCallback with WireMock.Net in production"
        ],
        correctIndex: 0,
        explanation: "Commit 24c9149 added BoundedHttpContent in ExternalAiGuardHandler so every consumer (including OllamaApiClient) is bounded on actual bytes read, bounded error prefixes via BoundedResponseReader, and sanitized OllamaException. Commit 0cedd35 added HttpRequestException sanitization in SanitizingOllamaClient so upstream ReasonPhrase strings cannot leak.",
        refPath: "src/Hemou.Infrastructure/Ai/SanitizingOllamaClient.cs"
      }
    ]
  },

  {
    id: "m14",
    code: "M-14",
    milestone: "M12",
    release: "v1.1.2",
    title: "Angular 16-Route SPA, CI/Test Pyramid, Delivery Plans & Audit Synthesis",
    subtitle: "All 16 Angular routes & roleGuards, 6 CI jobs, CHANGELOG v0.1.0–v1.1.2, 10 test folders & verified v1.1.2 counts, docs/plans/*, 14 audit-hardening case studies & 9-screenshot gallery",
    objectives: [
      "Audit every one of the 16 Angular routes in web/src/app/app.routes.ts, their exact roleGuard mappings, fetch() SSE + 401 refresh, offline PDF.js, DOMPurify, lazy Cytoscape, and Chromium focus trapping.",
      "Map the 6 CI jobs in .github/workflows/ci.yml, the v0.1.0–v1.1.2 CHANGELOG timeline, all 10 test folders (9 in Hemou.slnx + Hemou.LoadTests), and the verified v1.1.2 test counts (plus the historical M12 0cedd35 baseline).",
      "Explain the 3-tier delivery governance in docs/plans/* (delivery-plan.md, credit-timing-audit.md, assumptions-register.md, m002–m011 prep digests).",
      "Synthesize the 14 real audit-hardening case studies across M4–M12 and navigate the full 9-screenshot visual gallery of Hemou's UI."
    ],
    diagramIds: [],
    screenshots: [
      { src: "../screenshots/chat.png", caption: "1/9 Chat (/): Streaming SSE chat shell, scope selector (Auto/Docs/Code/API Specs), citations & preview drawer" },
      { src: "../screenshots/library.png", caption: "2/9 Library (/library): ACL-filtered Document Library with type/tag/revision filters and download/preview" },
      { src: "../screenshots/jobs.png", caption: "3/9 Jobs (/jobs, Admin): Ingestion job monitoring, queued/running counters, and re-processing triggers" },
      { src: "../screenshots/contracts.png", caption: "4/9 Contracts (/contracts, /contracts/:id): OpenAPI/AsyncAPI/Protobuf explorer with effective-auth & schema tree" },
      { src: "../screenshots/impact.png", caption: "5/9 Impact (/impact, /impact/:nodeId): Lazy Cytoscape.js service graph explorer with provenance & edge evidence drawer" },
      { src: "../screenshots/privacy.png", caption: "6/9 Privacy (/privacy): GDPR Data Subject Request Export/Delete self-service & Admin panel" },
      { src: "../screenshots/audit.png", caption: "7/9 Audit (/audit, Admin): Hash-chained audit log viewer, filters, JSON/CSV export & live /verify check" },
      { src: "../screenshots/evaluation.png", caption: "8/9 Evaluation (/evaluation, Admin): Golden-dataset runs, faithfulness/recall@10/citation metrics & honest Diagnostic/Unmeasured labels" },
      { src: "../screenshots/admin.png", caption: "9/9 Admin (/admin, Admin): Sources (DataClassification + egress toggle), index profiles, per-stage AI providers, test-connection & access review" }
    ],
    decisionIds: [
      "X-06", "X-07", "X-08", "X-09", "X-10",
      "M4-R1", "M4-R2", "M4-R4", "M4-R8",
      "M5-D1", "M5-D2", "M5-D3", "M5-D4", "M5-D5", "M5-D6"
    ],
    sections: [
      {
        heading: "1. Complete 16-Route Angular 21 SPA, Role Guards & Client Security Invariants",
        bodyHtml: `
<p><code>web/src/app/app.routes.ts</code> registers <strong>16 routes</strong>: eager root <code>''</code> (<code>ChatComponent</code>), custom <code>codeSnapshotMatcher</code> (<code>/code/:repo/:commit/*path</code>), and 14 lazy-loaded routes protected by <code>roleGuard([...])</code> (which triggers OIDC login if unauthenticated or redirects to <code>'/'</code> if roles are missing):</p>
<table>
  <thead>
    <tr><th>Route(s)</th><th>Target Component</th><th>Exact <code>roleGuard</code> Roles</th></tr>
  </thead>
  <tbody>
    <tr><td><code>''</code></td><td><code>ChatComponent</code> (eager root shell)</td><td><em>(no route <code>roleGuard</code>; authenticated via <code>AuthService</code> / <code>ChatStreamService</code>)</em></td></tr>
    <tr><td><code>library</code>, <code>code</code>, <code>codeSnapshotMatcher</code>, <code>contracts</code>, <code>contracts/:id</code>, <code>impact</code>, <code>impact/:nodeId</code>, <code>privacy</code>, <code>workflows/:id</code> (9 routes)</td><td><code>DocumentLibraryComponent</code>, <code>CodeExplorerComponent</code>, <code>ApiContractsComponent</code>, <code>ImpactExplorerComponent</code>, <code>DataSubjectRequestsComponent</code>, <code>WorkflowStatusComponent</code></td><td><code>['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin']</code></td></tr>
    <tr><td><code>review</code></td><td><code>ReviewQueueComponent</code></td><td><code>['DocumentController', 'Admin']</code></td></tr>
    <tr><td><code>approvals</code></td><td><code>ApprovalsInboxComponent</code></td><td><code>['Approver', 'Admin']</code></td></tr>
    <tr><td><code>jobs</code>, <code>audit</code>, <code>evaluation</code>, <code>admin</code> (4 routes)</td><td><code>IngestionJobsComponent</code>, <code>AuditViewerComponent</code>, <code>EvalDashboardComponent</code>, <code>AdminDashboardComponent</code></td><td><code>['Admin']</code></td></tr>
  </tbody>
</table>
<ul>
  <li><strong><code>fetch()</code> SSE + 401 Single Refresh (<code>ChatStreamService</code>):</strong> streams <code>POST /api/chat/stream</code> via <code>fetch()</code> + <code>TextDecoderStream</code> + <code>SseParser</code> because native <code>EventSource</code> cannot send JSON bodies or <code>Authorization: Bearer</code> headers; on <code>401</code> it calls <code>forceRefreshToken()</code> once and prompts re-login if still unauthorized or expired mid-stream.</li>
  <li><strong>Offline PDF.js &amp; Lazy Cytoscape (<code>X-06</code>):</strong> <code>web/angular.json</code> copies <code>pdf.worker.min.mjs</code> from <code>node_modules/pdfjs-dist/build</code> to <code>/assets</code>; <code>ImpactGraphRenderer</code> dynamically imports <code>cytoscape</code> (MIT) on demand so the initial bundle stays under the <code>500kB</code> warning / <code>1MB</code> error budget.</li>
  <li><strong>DOMPurify &amp; Chromium Focus Trap:</strong> <code>sanitizeMarkdownToHtml</code> (<code>markdown-sanitizer.ts</code>) runs <code>marked.parse</code> through a strict <code>DOMPurify</code> tag/attribute/<code>https</code>-URI allowlist (banning <code>script</code>, <code>svg</code>, <code>iframe</code>, <code>style</code>, event handlers, and <code>data-*</code>). <code>SourcePreviewDrawerComponent</code> traps keyboard focus in Chromium by focusing <code>closeBtn</code> via <code>queueMicrotask</code> and handling <code>Escape</code> + wrapping <code>Tab</code>/<code>Shift+Tab</code> across focusable elements inside <code>drawerEl</code>.</li>
</ul>
        `,
        codeRefs: [
          "web/src/app/app.routes.ts",
          "web/src/app/core/auth/role.guard.ts",
          "web/src/app/core/chat/chat-stream.service.ts",
          "web/src/app/core/security/markdown-sanitizer.ts",
          "web/src/app/features/preview/source-preview-drawer/source-preview-drawer.component.ts",
          "web/angular.json"
        ]
      },
      {
        heading: "2. CI Pipeline (6 Jobs), CHANGELOG Timeline & Verified v1.1.2 Test Pyramid",
        bodyHtml: `
<p><code>.github/workflows/ci.yml</code> executes <strong>6 independent CI jobs</strong> on every push/PR to <code>develop</code> and <code>master</code>:</p>
<ol>
  <li><strong><code>dotnet</code>:</strong> .NET 10 restore, <code>dotnet build Hemou.slnx --no-restore -warnaserror</code>, full <code>dotnet test Hemou.slnx</code> (unit, architecture, API, Testcontainers), and transitive NuGet vulnerability scan (failing on Critical/High).</li>
  <li><strong><code>web</code>:</strong> Node 22 <code>npm ci</code>, <code>npm run lint</code> (<code>tsc</code> check), headless Vitest (<code>npm test -- --watch=false</code>), production <code>npm run build</code>, and <code>npm audit --audit-level=high</code>.</li>
  <li><strong><code>secret-scan</code>:</strong> full-history scan (<code>fetch-depth: 0</code>) using pinned MIT <code>gitleaks v8.30.1</code> verified against its expected SHA-256 digest.</li>
  <li><strong><code>docker-build</code>:</strong> verifies both <code>src/Hemou.Api/Dockerfile</code> and <code>web/Dockerfile</code> build cleanly.</li>
  <li><strong><code>eval-smoke</code>:</strong> runs <code>EvaluationSmokeIntegrationTests</code> deterministically with frozen embeddings (zero Ollama dependency).</li>
  <li><strong><code>ops-validation</code>:</strong> validates all 4 Compose overlay/profile combinations (<code>local</code>/<code>prod</code> &times; default/<code>observability</code>), executes <code>./scripts/ops/test-alert-rules.sh</code> (<code>promtool</code>/<code>amtool</code>), and validates <code>docker/caddy/Caddyfile</code> via the digest-pinned Caddy image.</li>
</ol>
<h4>10 Test Folders &amp; Verified <code>v1.1.2</code> Counts</h4>
<p>The repository contains <strong>10 test folders</strong> under <code>tests/</code>: <strong>9 <code>.csproj</code> assemblies</strong> listed in <code>Hemou.slnx</code> plus <strong><code>tests/Hemou.LoadTests/</code></strong> (Apache JMeter <code>.jmx</code> plans, explicitly <strong>NOT</strong> in <code>Hemou.slnx</code>). Verified <code>v1.1.2</code> counts (per <code>README.md</code>, commit <code>8e42d08</code>):</p>
<ul>
  <li><strong>.NET (non-performance assemblies):</strong> <strong>1,113 passing tests</strong> across the 8 non-performance test assemblies in <code>Hemou.slnx</code> (<code>Hemou.Performance.Tests</code> runs separately as the 9th <code>.csproj</code>).</li>
  <li><strong>Angular SPA (<code>web/</code>):</strong> <strong>120 Vitest tests</strong> across <strong>39 spec files</strong> and <strong>11 Playwright E2E tests</strong> across <strong>10 spec files</strong> (including <code>m12-external-ai-admin.spec.ts</code>).</li>
  <li><strong>Historical M12 Baseline (<code>0cedd35</code>):</strong> at M12 completion (before O1 A1 runtime-split, OIDC config, and admin-regex tests in <code>v1.1.0</code>), the suite recorded 1,025 passed .NET tests (<code>Hemou.Api.Tests</code>: 284, <code>Hemou.Application.Tests</code>: 68, <code>Hemou.Architecture.Tests</code>: 79, <code>Hemou.CorpusGenerator.Tests</code>: 3, <code>Hemou.Domain.Tests</code>: 101, <code>Hemou.Infrastructure.Tests</code>: 363, <code>Hemou.MockInternalApi.Tests</code>: 17, <code>Hemou.Security.Tests</code>: 112), 109/109 Vitest across 38 files, and 11/11 Playwright E2E.</li>
</ul>
<h4><code>CHANGELOG.md</code> Progression (<code>v0.1.0</code> &ndash; <code>v1.1.2</code>)</h4>
<p><code>0.1.0</code> (M0 foundation) &rarr; <code>0.2.0</code> (M1 DDD/CQRS/Open File Model + L1–L7 fixes) &rarr; <code>v0.3.0</code>–<code>v0.8.0</code> (M2–M7 Doc Intel, Hybrid Search, OIDC/Tools, Workflows/Approvals, Outbox/Audit/Eval, ParseWorker/Admin/ASVS L2) &rarr; <code>v0.9.0</code>–<code>v0.11.0</code> (M8–M10 Track B Code, Contracts/Router, Service Graph/GraphRAG) &rarr; <code>v1.0.0</code> (M11 Prod Readiness, DSRs, Compliance, PG-1..PG-8) &rarr; <code>v1.1.0</code> (M12 External AI Ingestion Providers &amp; Egress Governance + O1 A1 Runtime Role Split &amp; Postgres Backplane, migrations <code>0021</code>–<code>0025</code>) &rarr; <code>v1.1.1</code> (digest-pinned base &amp; permissive dependency updates) &rarr; <code>v1.1.2</code> (modernized README, synced ERD through <code>0025</code> &amp; docs).</p>
        `,
        codeRefs: [
          ".github/workflows/ci.yml",
          "Hemou.slnx",
          "CHANGELOG.md",
          "tests/Hemou.LoadTests/README.md",
          "web/e2e/m12-external-ai-admin.spec.ts"
        ]
      },
      {
        heading: "3. Delivery Governance (docs/plans/*) & 14 Real Audit-Hardening Case Studies",
        bodyHtml: `
<p><code>docs/plans/delivery-plan.md</code>, <code>docs/plans/credit-timing-audit.md</code>, <code>docs/plans/assumptions-register.md</code> (<code>A-01</code>–<code>A-14</code>), and the ten milestone prep digests (<code>m002-prep-digest.md</code>–<code>m011-prep-digest.md</code>) document the 3-tier execution and audit workflow (<code>X-10</code>): Coordinator (1x, event-driven <code>notify_on_idle</code>, 85% budget guard, pipelined prep digests) &rarr; Opus Lead (15x, &le; 4 phase-gated turns, &le; 30 tool calls, delegates mechanical diff checks to a 1x <code>code-review</code> subagent) &rarr; Coding Worker (1x, 3–5 commit phase batches + self-verification gate) &rarr; Read-Only Auditor (1x, Deep audit for M1/M4/M5/M7/M11, Light for M2/M3/M6/M8/M9/M10, single authoritative full-suite re-run pinned to HEAD SHA)—cutting projected M1–M11 turn-billed premium from <strong>~2,015 to ~930 (-54%)</strong>.</p>
<h4>Synthesis of 14 Real Audit-Hardening Case Studies (M4–M12)</h4>
<ol>
  <li><strong><code>M4-R1</code> (License):</strong> Replaced commercial-transitive <code>JsonSchema.Net</code> (OSMFEULA) with pure-BCL <code>JsonSchemaToolArgumentValidator</code> + <code>ToolSchemaStartupValidator</code>.</li>
  <li><strong><code>M4-R2</code> (OIDC Least Privilege):</strong> Set <code>fullScopeAllowed: false</code> on <code>hemou-web</code> so <code>workorders:read</code>/<code>changerequests:read</code> never issue to <code>Reader</code> JWTs.</li>
  <li><strong><code>M4-R4</code> (Admin ACL Parity):</strong> Tightened <code>/api/knowledge/documents/{id}/chunks</code> to <code>RequireAdmin</code> <em>plus</em> document ACL (<code>403</code> vs <code>404</code>).</li>
  <li><strong><code>M4-R8</code> (Prompt Budget):</strong> Added post-tool prompt re-budgeting (<code>MaxToolResultTokens = 1024</code>) preserving nonce delimiters inside the 4096-token budget.</li>
  <li><strong><code>M5-D1</code> (NuGet Vuln):</strong> Pinned <code>Microsoft.Data.Sqlite</code> to <code>10.0.15</code> to resolve <code>NU1903</code> (<code>GHSA-2m69-gcr7-jv3q</code>) under <code>-warnaserror</code>.</li>
  <li><strong><code>M5-D2</code> (ETag Preconditions):</strong> Added <code>GET /work-orders/{id}</code> in <code>Hemou.MockInternalApi</code> for deterministic <code>ActionDiff</code> &amp; RFC 9110 <code>If-Match</code> checks.</li>
  <li><strong><code>M5-D3</code> (Optional Write Scopes):</strong> Extended <code>KeycloakRealmJsonTests</code> across <code>optionalClientScopes</code> for <code>workorders:write</code> and <code>changerequests:write</code>.</li>
  <li><strong><code>M5-D4</code> (Context Isolation):</strong> Placed <code>IWorkflowToolCatalog</code> &amp; <code>IDocumentAclChecker</code> in <code>Workflow.Contracts</code> (implemented by Knowledge) to satisfy <code>BoundedContextIsolationTests</code>.</li>
  <li><strong><code>M5-D5</code> (EF ComplexProperty):</strong> Mapped <code>ActionDiff</code> as an EF Core <code>ComplexProperty</code> to avoid owned-entity shadow keys against <code>PersistenceSchemaConventionTests</code>.</li>
  <li><strong><code>M5-D6</code> (Placeholder Tool Filter):</strong> Filtered unimplemented <code>create_work_order</code> out of <code>ListEnabledTools()</code> while keeping it registered for M4 security tests.</li>
  <li><strong><code>DSR-1</code> / <code>DSR-2</code> / <code>DSR-3</code> (M11 Privacy Audit):</strong> Matched both <code>&lt;sub&gt;</code> and <code>user:&lt;sub&gt;</code> via <code>DataSubjectPrincipals</code>, invalidated retrieval cache post-redaction, and added hourly <code>DsrRetentionWorker</code> (365d).</li>
  <li><strong><code>OPS-1</code>–<code>OPS-5</code> (M11 Ops Audit):</strong> Enforced <code>PreMigrationBackupRequired</code> outside Dev/Local, added <code>git</code> + writable Track B volume, Npgsql-to-<code>PG*</code> dump conversion, SIGKILL chaos scripts, and rootless xattr-stripped <code>hemou/caddy</code>.</li>
  <li><strong><code>0386405</code> (M12 Global SSRF):</strong> Routed permitted unbound external global AI clients through <code>ExternalEndpointValidator</code> and rebuilt them over <code>"HemouExternalAi"</code>.</li>
  <li><strong><code>24c9149</code> + <code>0cedd35</code> (M12 Response &amp; Error Hardening):</strong> Wrapped external HTTP responses in <code>BoundedHttpContent</code> + <code>BoundedResponseReader</code> and scrubbed both <code>OllamaException</code> and <code>HttpRequestException</code> <code>ReasonPhrase</code> strings in <code>SanitizingOllamaClient</code>.</li>
</ol>
        `,
        codeRefs: [
          "docs/plans/delivery-plan.md",
          "docs/plans/credit-timing-audit.md",
          "docs/plans/assumptions-register.md",
          "docs/plans/m010-prep-digest.md",
          "docs/plans/m011-prep-digest.md",
          "docs/assumptions-and-decisions.md"
        ]
      }
    ],
    codeTrace: [
      { path: "web/src/app/app.routes.ts", role: "Defines all 16 Angular SPA routes including '' root, codeSnapshotMatcher, and exact roleGuard arrays" },
      { path: "web/src/app/core/auth/role.guard.ts", role: "Auth initialization + OIDC redirect + role check redirecting unauthorized roles to '/'" },
      { path: "web/src/app/core/chat/chat-stream.service.ts", role: "fetch() SSE streaming with Bearer JWT, single 401 token refresh, and mid-stream expiry handling" },
      { path: "web/src/app/core/security/markdown-sanitizer.ts", role: "marked + DOMPurify strict tag/attribute/URI sanitization blocking scripts, SVG, and data attributes" },
      { path: "web/src/app/features/preview/source-preview-drawer/source-preview-drawer.component.ts", role: "Source preview drawer with microtask close focus, Escape handling, and Tab/Shift+Tab focus trap" },
      { path: ".github/workflows/ci.yml", role: "6-job CI pipeline (dotnet, web, secret-scan gitleaks v8.30.1, docker-build, eval-smoke, ops-validation)" },
      { path: "Hemou.slnx", role: "Solution file containing 9 .NET test projects (excluding tests/Hemou.LoadTests JMeter suite)" },
      { path: "CHANGELOG.md", role: "Complete v0.1.0–v1.1.2 release and audit-fix chronology" },
      { path: "docs/plans/delivery-plan.md", role: "3-tier Coordinator/Opus/Hydrogen/Auditor delivery model, phase batching, and credit ledger" },
      { path: "docs/plans/credit-timing-audit.md", role: "Analysis cutting projected M1–M11 turn-billed premium by ~54% (~2,015 to ~930)" }
    ],
    quiz: [
      {
        id: "m14-q1",
        question: "In web/src/app/app.routes.ts, which routes are restricted exclusively to ['Admin'], and which roles can access /review and /approvals?",
        options: [
          "Only /admin is Admin-only; Engineer can access /review and /approvals",
          "contracts, impact, and evaluation require ['Engineer', 'Admin']",
          "privacy, audit, and jobs require ['Admin']; all other routes have no roleGuard",
          "jobs, audit, evaluation, and admin require ['Admin']; review requires ['DocumentController', 'Admin']; approvals requires ['Approver', 'Admin']"
        ],
        correctIndex: 3,
        explanation: "web/src/app/app.routes.ts guards jobs, audit, evaluation, and admin with ['Admin']; review with ['DocumentController', 'Admin']; approvals with ['Approver', 'Admin']; and the remaining 9 guarded routes (including codeSnapshotMatcher and workflows/:id) with all 5 roles, while '' is the root ChatComponent.",
        refPath: "web/src/app/app.routes.ts"
      },
      {
        id: "m14-q2",
        question: "Which 6 jobs run in .github/workflows/ci.yml, and how is secret scanning kept compliant with Hemou's permissive-only licensing policy?",
        options: [
          "build, test, lint, sonar, deploy, grafana-check; uses gitleaks-action@v2",
          "dotnet, web, secret-scan, docker-build, eval-smoke, and ops-validation; secret-scan downloads the pinned MIT gitleaks v8.30.1 CLI binary and verifies its SHA-256 instead of commercial gitleaks-action@v2",
          "dotnet, angular, trivy, k6-load, eval-live, and helm-lint; uses commercial Trivy Enterprise",
          "backend, frontend, ollama-eval, caddy-build; skips secret scanning in PRs"
        ],
        correctIndex: 1,
        explanation: "ci.yml defines dotnet, web, secret-scan, docker-build, eval-smoke, and ops-validation. secret-scan verifies the SHA-256 of pinned MIT gitleaks v8.30.1 directly, avoiding gitleaks-action@v2's commercial license.",
        refPath: ".github/workflows/ci.yml"
      },
      {
        id: "m14-q3",
        question: "As of release v1.1.2 (commit 8e42d08), what is the test footprint across tests/ and web/?",
        options: [
          "10 .csproj projects in Hemou.slnx totaling 500 .NET tests and 25 Vitest tests",
          "8 test folders totaling 1,113 Vitest tests and 120 Playwright tests",
          "10 test folders (9 .csproj in Hemou.slnx + JMeter tests/Hemou.LoadTests outside it); 1,113 passing .NET tests across 8 non-performance assemblies, 120 Vitest tests across 39 spec files, and 11 Playwright E2E tests across 10 spec files",
          "9 test folders where Hemou.LoadTests is executed during dotnet test Hemou.slnx"
        ],
        correctIndex: 2,
        explanation: "Hemou.slnx includes 9 test .csproj projects while tests/Hemou.LoadTests holds JMeter .jmx plans outside the solution. As of v1.1.2 (8e42d08), README.md records 1,113 passing .NET tests across 8 non-performance assemblies, 120 Vitest tests across 39 spec files, and 11 Playwright E2E tests across 10 spec files (up from the historical M12 0cedd35 baseline of 1,025 .NET / 109 Vitest across 38 files / 11 Playwright E2E).",
        refPath: "Hemou.slnx"
      },
      {
        id: "m14-q4",
        question: "How did the Optimized Plan A governance in docs/plans/delivery-plan.md and credit-timing-audit.md reduce projected M1–M11 turn-billed premium by ~54% (~2,015 -> ~930) without weakening quality?",
        options: [
          "By phase-batching Opus Lead reviews to <=4 turns/milestone (delegating mechanical diff checks to 1x code-review), pinning Hydrogen self-verified evidence to HEAD SHA, pipelining prep digests, and running a single authoritative Auditor re-run",
          "By skipping independent audits and running parallel feature branches on the 4.8 GB VM",
          "By replacing all Testcontainers integration tests with mocks",
          "By running Opus 15x on every individual commit and polling it for status"
        ],
        correctIndex: 0,
        explanation: "Opus 15x turns drove ~88% of baseline premium. Phase-batching commits into <=4 Opus turns, delegating mechanical checks to a 1x subagent, eliminating Coordinator status pings (notify_on_idle), pipelining prep digests, and making the Auditor the single full-suite re-run cut projected premium from ~2,015 to ~930.",
        refPath: "docs/plans/credit-timing-audit.md"
      }
    ]
  }
];

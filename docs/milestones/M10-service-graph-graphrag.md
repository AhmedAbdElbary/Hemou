# M10: Service Dependency Graph and GraphRAG

---

## 1. Target

- **Goal and business value:** Deliver an intermediate Track B milestone (`v0.11.0`) by building a Postgres-backed service dependency graph extracted from repositories, API/AsyncAPI/Protobuf contracts, gRPC stubs, and deployment manifests; integrating ACL-filtered GraphRAG traversal into `Retrieval` so multi-hop impact questions are answered with exact commit-pinned code/contract citations; and delivering an interactive Impact / Blast-Radius Explorer UI in Angular.
- **User stories covered:**
  - **US-7:** "Which services break if I change the `OrderPlaced` event schema?" (also covering `OrderCreated` / event-schema impact fixtures). Hemou traverses the service dependency graph, combines graph edges with code and API contract chunks from the same commit snapshot, and returns the **potentially affected services within the indexed snapshot visible to you** (never claiming "exact breakage") with file, line, and contract citations.
- **Release tag:** `v0.11.0` *(final `PG-1`–`PG-8` sign-off, full showcase, and `v1.0.0` move to M11 Production Readiness)*
- **In-scope PRD requirement IDs (primary owner — 1 ID):**
  - Track B Service Dependency Graph & GraphRAG: `FR-DEV-4`
- **Explicit extensions of earlier PRD IDs:**
  - `FR-RET-5`: extends `IQueryRouter` to detect dependency / impact / blast-radius intent and combine vector/FTS retrieval with GraphRAG neighborhood expansion.
  - `FR-EVAL-1`, `FR-EVAL-2`: adds US-7 blast-radius and multi-hop dependency questions to `eval/golden-dataset.json` and verifies M10's own feature eval.
- **Explicitly out of scope:**
  - Final `v1.0.0` production readiness, `PG-1`–`PG-8` final sign-off, full showcase, and DR/compliance sign-off (M11)
  - External graph databases or Apache AGE (decision: stays on Postgres recursive CTEs — while Apache AGE 1.6 supports PostgreSQL 17, recursive CTEs keep a single Postgres image and simple relational ACL predicates; `IServiceGraphRepository` keeps storage swappable)
  - Live runtime APM/service-mesh trace ingestion (graph is statically extracted from Git repos, API contracts, and manifests)

---

## 2. Entry criteria and dependencies

| Dependency | Requirement |
| :--- | :--- |
| Earlier milestones | M9 (`v0.10.0`) merged on `develop`: `SoftwareKnowledge` repos, AST symbols, `ApiContract`s, `code` + `api_specs` profiles, `IQueryRouter` |
| Synthetic multi-service graph fixture | `samples/repos/` (`order-service`, `billing-service`, `notification-worker`) with explicit `OrderCreated` publisher/consumer edges, HTTP client calls, and `docker-compose.yml` service links |
| Angular graph visualization | Permissively licensed lightweight graph/diagram renderer (e.g. Mermaid.js MIT or Cytoscape.js MIT) for the Impact Explorer |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 + DDD rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Database migrations for `service_nodes`, repository-owned `node_assertions`, and `graph_edges` | `src/Hemou.Infrastructure/Persistence/Migrations/` | DbUp migrations separating canonical identity from repository-owned assertions: `service_nodes` (id, canonical_key unique, node_kind [`Service`\|`Endpoint`\|`Channel`\|`EventMessage`\|`Schema`\|`DataStore`\|`Repository`]), `node_assertions` (id, node_id, repository_id, commit_sha, display_name, aliases_json, metadata_json, provenance [`declared`\|`inferred`\|`unresolved`], confidence, allowed_principals GIN index), `graph_edges` (id, from_node_id, to_node_id, edge_kind [`Calls`\|`Publishes`\|`Consumes`\|`OwnsEndpoint`\|`OwnsSchema`\|`UsesPayloadSchema`\|`ReadsWrites`], protocol [`http`\|`grpc`\|`amqp`\|`kafka`\|`sql`\|`other`], repository_id, commit_sha, evidence_file_path, evidence_line_range, provenance [`declared`\|`inferred`\|`unresolved`], confidence, allowed_principals GIN index; unique `(from_node_id, to_node_id, edge_kind, protocol, repository_id)`) | — | Testcontainers migration test verifying canonical uniqueness, per-repository assertion separation, cascades on repo re-sync/delete, and GIN ACL indexes | Within budget (2 migration files) |
| **C2** | `ServiceNode` aggregate, canonical-key rules & static extractors (HTTP, gRPC, messaging, DB) (`FR-DEV-4`) | `src/Hemou.Domain/SoftwareKnowledge/`, `src/Hemou.Application/SoftwareKnowledge/`, `src/Hemou.Infrastructure/SoftwareKnowledge/Graph/` | Domain: **`ServiceNode` aggregate root** (canonical identity + repository-owned `NodeAssertion` and `GraphEdge` projections/inputs; visible metadata derived strictly from authorized assertions; re-sync or delete removes ONLY that repository's assertions/edges; canonical keys: services = stable org/app identity with repo names as aliases; endpoints = owning service + protocol + normalized method + route, or FQN gRPC service/method; channels/topics = protocol + broker/cluster/vhost scope + address; events/messages = qualified message identity linked to channel + schema; schemas = owner/namespace + qualified name + version; preserves meaningful case & version; merges ONLY on explicit identity evidence or configured aliases), `ProvenanceKind` (`declared`, `inferred`, `unresolved`), `EvidenceLocator` (repo, path, line range, commit SHA), `IServiceNodeRepository`; Application: `RebuildRepositoryGraphSliceCommand`, public Application read contract `IServiceGraphReadService`; Infrastructure extractors: `AsyncApiGraphExtractor` (messaging channels, events, payload schemas), `OpenApiAndHttpGraphExtractor` (HTTP endpoints & calls), **`GrpcGraphExtractor`** (explicit `.proto` service/method definitions & gRPC client/server call extraction), `ManifestAndDbGraphExtractor` (deployment manifests & database read/write relations), `EfServiceNodeRepository` | `Hemou:CodeKnowledge:Graph:{MaxTraversalDepth, MaxExpandedNodes, MaxExpandedEdges, QueryTimeoutSeconds}` | Unit tests per extractor across HTTP, **gRPC**, messaging, and database fixtures with expected impact paths; shared-node reconciliation, key-collision, and repo removal/re-sync tests | **Flag (>5 files / >200 lines):** `ServiceNode` aggregate + canonical key rules + 4 extractors (incl. gRPC) + EF repo |
| **C3** | Bounded recursive CTE Blast-Radius queries & GraphRAG integration (`FR-DEV-4`, `FR-RET-5`) | `src/Hemou.Application/SoftwareKnowledge/`, `src/Hemou.Application/Retrieval/`, `src/Hemou.Infrastructure/SoftwareKnowledge/Graph/`, `src/Hemou.Infrastructure/Retrieval/`, `src/Hemou.Api/Endpoints/` | Dapper read implementation behind `SoftwareKnowledge`'s public `IServiceGraphReadService` contract (enforced by architecture tests — `Retrieval` never queries graph tables directly): cycle-safe Postgres recursive CTEs defining explicit edge directions, protocol, and upstream/downstream traversal rules across every relation type (including ownership and payload-schema relations), checking ACLs independently on **node assertions, edges, and evidence** at the starting point and at **every hop**; clamps depth to server maximum and bounds expansion nodes, edges/paths, and execution time (returning a `truncated` flag when bounds hit); `IGraphRagExpander` in `Retrieval`: authorized seed entity resolution with disambiguation (falls back to hybrid search or abstains when ambiguous), bounded expansion, evidence fetched from the **same commit snapshot**, deduplication, rank-only RRF fusion with hybrid candidates, ACL re-check before ranking, and 4096-token budget reserving instructions, history, and answer; API endpoints: `GET /api/graph/nodes`, `GET /api/graph/nodes/{id}/impact` | `Hemou:Retrieval:GraphRag:{Enabled, DefaultMaxDepth, ServerMaxDepth, MaxExpandedNodes, MaxExpandedEdges, MaxExpandedChunks, QueryTimeoutSeconds}` | Testcontainers integration tests: HTTP, gRPC, messaging (`OrderPlaced` & `OrderCreated`), and DB impact fixtures; traversal starting from a `Schema` node; **hidden intermediate node** test (no transitive existence leak); ambiguous seed resolution fallback/abstention; high-fan-out truncation test; stale-evidence snapshot consistency; token budget within 4096 | **Flag (>5 files / >200 lines):** bounded recursive CTE service + GraphRAG expander + API endpoints |
| **C4** | Angular Impact / Blast-Radius Explorer UI (`FR-DEV-4`, US-7) | `web/src/app/features/graph/`, `web/src/app/features/chat/` | `ImpactExplorerComponent` (node search, upstream/downstream/both toggle, depth slider clamped to server max, interactive dependency graph via Cytoscape.js or Mermaid showing confidence/provenance badges [`declared`/`inferred`/`unresolved`], explicit banner when results are **truncated** by workload bounds, framing copy stating **"potentially affected services within the indexed snapshot visible to you"** — never "exact breakage" — and clickable edge evidence drawer linking to exact commit-pinned code file/line or API contract); chat inline link opening Impact Explorer | — | Angular unit tests (truncation banner, provenance badges, wording) + Playwright e2e smoke test for **US-7** (`OrderPlaced` event schema impact → cited answer + Impact Explorer view) | **Flag (>5 files / >200 lines):** graph visualization + truncation/provenance UI + evidence drawer + Playwright US-7 e2e |
| **C5** | M10 feature evaluation dataset, ADR & docs (`v0.11.0`) | `eval/golden-dataset.json`, `docs/`, `README.md` | Add US-7 `OrderPlaced` and multi-hop blast-radius questions (including negative cases) to `eval/golden-dataset.json`; ADR `0014-postgres-service-graph-and-graphrag.md` (recording Postgres recursive CTEs vs Apache AGE rationale); update `docs/configuration.md`, `docs/security.md`, `README.md` for `v0.11.0` | — | M10 feature eval + `Hemou.Security.Tests` + `Hemou.Architecture.Tests` + Playwright e2e green | Within budget (eval + docs) |

---

## 4. Domain design

| Aspect | M10 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `SoftwareKnowledge` (`ServiceGraph` nodes/edges + static extractors), `Retrieval` (`IGraphRagExpander` + `IQueryRouter` impact intent) |
| **Aggregates & invariants** | **`ServiceNode`** (`SoftwareKnowledge`): aggregate root for canonical service/endpoint/channel/event/schema/datastore identity; repository slices are treated as rebuild inputs/projections (`NodeAssertion` + `GraphEdge` rows owned by `RepositoryId`); visible metadata derives ONLY from authorized assertions; re-sync or delete removes ONLY that repository's contribution; no duplicate `(FromNodeId, ToNodeId, EdgeKind, Protocol, RepositoryId)`; merges occur ONLY on explicit identity evidence or configured aliases. |
| **Value objects** | `ServiceNodeId`, `CanonicalKey`, `NodeAssertion`, `GraphEdge`, `NodeKind`, `EdgeKind`, `ProtocolKind`, `ProvenanceKind` (`declared`, `inferred`, `unresolved`), `EvidenceLocator` (`RepositoryId`, `CommitSha`, `FilePath`, `LineRange`), `BlastRadiusResult` (includes `Truncated` flag). |
| **Domain & integration events** | Domain event: `ServiceGraphUpdated` (`SoftwareKnowledge`). |
| **Commands / Queries (Mediator)** | Commands: `RebuildRepositoryGraphSliceCommand` (triggered on `RepositorySynced` / `ApiContractIndexed`). Public Application read contract: `IServiceGraphReadService` (`SearchGraphNodesQuery`, `GetBlastRadiusQuery`, `GetGraphNeighborhoodQuery` — Dapper read side inside `SoftwareKnowledge`). |
| **Repositories (EF Core write)** | `IServiceNodeRepository`. |
| **Context boundary rules** | Graph reads from `Retrieval` (`IGraphRagExpander`) go **exclusively** through `SoftwareKnowledge`'s public Application contract (`IServiceGraphReadService`) — never through `SoftwareKnowledge` domain types, write repositories, or tables directly. Enforced by `Hemou.Architecture.Tests` across all layers including Infrastructure. |

---

## 5. Workflow

### (a) M10 Runtime Flow

```mermaid
flowchart LR
    subgraph Extraction[Static Extraction on Repo Sync]
        CODE[AST Symbols] & API[OpenAPI / AsyncAPI / Proto] & MAN[Docker / K8s Manifests] --> EXT[Graph Extractors]
        EXT --> GDB[(Postgres: graph_nodes + graph_edges + ACL)]
    end

    USER[Developer: 'Which services break if I change OrderCreated?'] --> ROUTER[IQueryRouter: Impact Intent]
    ROUTER --> CTE[Recursive CTE Blast-Radius Query: Cycle-Safe + Per-Hop ACL]
    CTE --> EXP[IGraphRagExpander: Fetch Linked code & api_specs Chunks]
    EXP --> LLM[Conversation: Grounded Blast-Radius Answer + Evidence Citations]
    GDB --> UI[Angular Impact / Blast-Radius Explorer]
```

### (b) Delivery Workflow

```mermaid
flowchart LR
    T[Teacher explains concepts] --> L[Learner hands M10 spec to Implementing Agent]
    L --> B[Agent works on feature/m10-service-graph-graphrag]
    B --> R[Review session]
    R --> F[Fixes applied]
    F --> PR[PR to develop]
    PR --> TAG[Release tag v0.11.0]
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Learns static dependency graph extraction, cycle-safe Postgres recursive CTEs, ACL-safe GraphRAG expansion, and interactive blast-radius UX; drives C1–C5 and demos US-7 (`v1.0.0`) |
| **Teacher / Coordinator** | Explains per-hop ACL filtering in graph traversal and why Postgres recursive CTEs beat premature graph-DB sprawl; audits M10 & `v1.0.0` release |
| **Implementing agent** | Implements C1–C5 on `feature/m10-service-graph-graphrag` with extractor, recursive CTE, security, and Playwright US-7 tests |
| **Reviewer** | Audits cycle termination, per-hop ACL enforcement (zero transitive existence leaks), evidence accuracy, and final `v1.0.0` portfolio completeness |

---

## 6. Acceptance criteria

| AC ID | Given / When / Then | PRD IDs | Verification |
| :--- | :--- | :--- | :--- |
| **AC-M10-1** | **Given** HTTP, **gRPC**, messaging, and database fixtures across synthetic repos (including shared-node reconciliation, canonical key collisions, repo removal/replay, and provenance types `declared`/`inferred`/`unresolved`), **When** synced, **Then** canonical keys follow the exact per-kind rules (preserving meaningful case/version, merging only on explicit identity evidence or configured aliases), `node_assertions` and `graph_edges` preserve per-repository ownership with commit-pinned `EvidenceLocator`s, and removing or re-syncing one repo updates only its own assertions/edges. | `FR-DEV-4` | Unit, integration (Testcontainers) |
| **AC-M10-2** | **Given** the real **US-7** `OrderPlaced` event schema question (plus negative cases, traversal starting from a `Schema` node, HTTP/gRPC/DB impact paths, ambiguous seed entity resolution, stale-evidence snapshot checks, and high-fan-out graphs), **When** processed via `IQueryRouter` + `IGraphRagExpander` + `IServiceGraphReadService`, **Then** authorized seed resolution disambiguates (falling back to hybrid search or abstaining when ambiguous), bounded traversal clamps depth and limits expanded nodes/edges/time (terminating cleanly on cycles and flagging truncation on high-fan-out), evidence is fetched from the same commit snapshot and fused via rank-only RRF within the 4096-token budget (reserving instructions, history, and answer), and answers state **"potentially affected services within the indexed snapshot visible to you"** with exact citations. | `FR-DEV-4`, `FR-RET-5` (US-7) | Integration (Testcontainers), eval, e2e (Playwright) |
| **AC-M10-3** | **Given** a multi-hop path containing a **hidden intermediate node** or restricted assertion/edge/evidence (`allowed_principals` excluding the caller), **When** blast-radius or GraphRAG traversal executes, **Then** ACLs are checked independently on node assertions, edges, and evidence at the starting point and at EVERY hop so hidden intermediate nodes, restricted metadata, and transitive paths never leak, and `Hemou.Architecture.Tests` verifies `Retrieval` reads graph data only via `SoftwareKnowledge`'s public `IServiceGraphReadService`. | `FR-DEV-4`, `QA-2`, `NFR-MAINT-1` | Security tests, architecture tests |
| **AC-M10-4** | **Given** a developer opening the Angular **Impact Explorer**, **When** selecting `OrderPlaced` (or a high-fan-out node), toggling upstream/downstream/both, and clicking an edge, **Then** the dependency graph renders with confidence/provenance badges, displays a truncation notice when workload bounds are hit, frames output as **"potentially affected services within the indexed snapshot visible to you"**, and opens exact commit-pinned file/line or contract evidence. | `FR-DEV-4` (US-7) | Angular unit, e2e (Playwright), demo |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Filtering ACLs only on the final result set instead of inside every recursive CTE hop | Unauthorized user discovers hidden intermediate services or transitive links (existence leak) | Check principal authorization independently on node assertions, edges, and evidence at the starting point and at EVERY hop of the recursive traversal |
| Recursive CTE without cycle tracking or workload bounds | Infinite query loop on circular dependencies (`A -> B -> A`) or memory/CPU exhaustion on high-fan-out nodes | Track visited node identifiers in the traversal path and skip any edge whose target node is already in the path; clamp depth to the server maximum and bound expanded nodes, edges/paths, and query execution time |
| Leaving stale graph assertions or edges behind when a repo removes an event consumer | False positives in blast-radius reports | Atomically replace only the assertions and edges owned by that `repository_id` inside `RebuildRepositoryGraphSliceCommand` without disturbing other repositories' assertions on shared canonical nodes |
| Overstating static analysis as guaranteed runtime breakage | Misleading developers when dynamic/unindexed callers exist | Tag every edge with provenance (`declared`, `inferred`, `unresolved`) and frame UI and chat output strictly as **"potentially affected services within the indexed snapshot visible to you"** |

---

## 8. Demo script and portfolio artifacts

- **Demo script (US-7 — `v0.11.0`):**
  1. Ask Hemou in chat: *"Which services are potentially affected if I change the `OrderPlaced` event schema?"* → inspect the blast-radius answer citing the AsyncAPI schema and downstream consumer code at the indexed commit.
  2. Click **Open in Impact Explorer** → interactively inspect upstream/downstream graph, provenance badges, and truncation indicator, and click edges to view exact code/contract evidence.
  3. Sign in as a user without access to a restricted intermediate service repo → repeat query and confirm zero leakage.
- **Portfolio artifacts (`v0.11.0`):**
  - Animated GIF / screenshots of US-7 Impact Explorer and blast-radius chat answer.
  - `docs/adr/0014-postgres-service-graph-and-graphrag.md`, updated `README.md`, `docs/configuration.md`, `docs/security.md`. *(Final `v1.0.0` showcase, `CHANGELOG.md`, and `PG-1`–`PG-8` sign-off move to M11.)*

---

## 9. Risks and open questions

- **Resolved design decisions:**
  - **Storage engine:** Stays on **Postgres recursive CTEs** rather than Apache AGE. While Apache AGE 1.6 supports PostgreSQL 17, recursive CTEs keep a single Postgres image and simple relational ACL predicates across node assertions, edges, and evidence.
  - **Release cadence:** M10 is intermediate release **`v0.11.0`**; final `v1.0.0` release sign-off moves to M11 Production Readiness.
- **Cross-repo canonical node reconciliation:** Repositories may refer to the same logical service or event under different local aliases. Standardize canonical key rules in `Hemou.Domain/SoftwareKnowledge` and merge only on explicit identity evidence or configured aliases.

---

## 10. Effort estimate

- **Estimated effort:** 24–32 hours (~3–4 weeks at 6–10 hours/week).
- **Expected file count:** ~26–34 production files (`ServiceGraph` domain/extractors/EF repo, recursive CTE queries, `IGraphRagExpander`, API endpoints, Angular Impact Explorer) and ~16–20 test files (including US-7 Playwright e2e & eval cases).

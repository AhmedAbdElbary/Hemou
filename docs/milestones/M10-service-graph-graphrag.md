# M10: Service Dependency Graph and GraphRAG

---

## 1. Target

- **Goal and business value:** Complete Hemou `v1.0.0` by building a Postgres-backed service dependency graph extracted from repositories, API/AsyncAPI/Protobuf contracts, and deployment manifests; integrating ACL-filtered GraphRAG traversal into `Retrieval` so multi-hop impact questions are answered with exact code/contract citations; and delivering an interactive Impact / Blast-Radius Explorer UI in Angular.
- **User stories covered:**
  - **US-7:** "Which services break if I change the `OrderCreated` event schema?" Hemou traverses the service dependency graph, combines graph edges with code and API contract chunks, and returns the exact downstream blast radius with file, line, and contract citations.
- **Release tag:** `v1.0.0`
- **In-scope PRD requirement IDs (primary owner — 1 ID):**
  - Track B Service Dependency Graph & GraphRAG: `FR-DEV-4`
- **Explicit extensions of earlier PRD IDs:**
  - `FR-RET-5`: extends `IQueryRouter` to detect dependency / impact / blast-radius intent and combine vector/FTS retrieval with GraphRAG neighborhood expansion.
  - `FR-EVAL-1`, `FR-EVAL-2`: adds US-7 blast-radius and multi-hop dependency questions to `eval/golden-dataset.json` and verifies them in the evaluation suite.
  - `PG-1`–`PG-8`: final `v1.0.0` portfolio release polish (complete README, full US-1–US-7 demo guide, CHANGELOG, and `v1.0.0` release notes).
- **Explicitly out of scope:**
  - External graph databases (Neo4j/Memgraph — Postgres relational graph + recursive CTEs keeps deployment lightweight and within the 4.8 GB RAM budget; `IServiceGraphRepository` keeps storage swappable)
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
| **C1** | Database migrations for `graph_nodes` and `graph_edges` | `src/Hemou.Infrastructure/Persistence/Migrations/` | DbUp migrations adding tables: `graph_nodes` (id, canonical_key unique, node_kind [`Service`\|`Endpoint`\|`EventTopic`\|`Schema`\|`DataStore`\|`Repository`], display_name, repository_id, metadata_json, allowed_principals GIN index), `graph_edges` (id, from_node_id, to_node_id, edge_kind [`Calls`\|`Publishes`\|`Consumes`\|`OwnsSchema`\|`ReadsWrites`], repository_id, evidence_file_path, evidence_line_range, confidence, allowed_principals GIN index; unique `(from_node_id, to_node_id, edge_kind, repository_id)`) | — | Testcontainers migration test verifying unique constraints, cascades on repo re-sync, and GIN ACL indexes | Within budget (2 migration files) |
| **C2** | `ServiceGraph` domain model & static graph extractors (`FR-DEV-4`) | `src/Hemou.Domain/SoftwareKnowledge/`, `src/Hemou.Application/SoftwareKnowledge/`, `src/Hemou.Infrastructure/SoftwareKnowledge/Graph/` | Domain: `GraphNode`, `GraphEdge`, `NodeKind`, `EdgeKind`, `EvidenceLocator`, `ServiceGraphSlice` (enforces unique edges, valid node kinds, and strict ACL inheritance from source `Repository` — an edge is visible ONLY to principals allowed on its source repo); domain event `ServiceGraphUpdated`; `IServiceGraphRepository`; Infrastructure extractors: `AsyncApiGraphExtractor` (extracts `Publishes`/`Consumes` edges to `EventTopic`/`Schema`), `OpenApiAndCodeGraphExtractor` (extracts `Service -> Endpoint`, `Service -> Calls -> Endpoint`), `ManifestGraphExtractor` (parses `docker-compose.yml` / K8s manifests for `Service -> DataStore` and service links), `EfServiceGraphRepository` | `Hemou:CodeKnowledge:Graph:{MaxTraversalDepth, MaxNodesPerQuery}` | Unit tests per extractor on synthetic sample repos; domain unit tests verifying deduplication and ACL inheritance | **Flag (>5 files / >200 lines):** graph domain types + 3 extractors + EF repo |
| **C3** | Recursive CTE Blast-Radius queries & GraphRAG integration (`FR-DEV-4`, `FR-RET-5`) | `src/Hemou.Application/Retrieval/`, `src/Hemou.Infrastructure/Retrieval/`, `src/Hemou.Api/Endpoints/` | Dapper read queries (using cycle-safe Postgres recursive CTEs with `MaxTraversalDepth` and SQL `allowed_principals` pre-filtering on EVERY hop): `GetBlastRadiusQuery` (upstream & downstream impact from any `Service`, `Endpoint`, `EventTopic`, or `Schema` node), `GetGraphNeighborhoodQuery`; `IGraphRagExpander` port in `Retrieval` invoked by `IQueryRouter` when dependency/impact intent is detected (merges graph-discovered paths & evidence locators with `code` + `api_specs` chunks); API endpoints: `GET /api/graph/nodes` (search/list nodes, ACL-filtered), `GET /api/graph/nodes/{id}/impact` (`direction=upstream\|downstream\|both`, `maxDepth`, ACL-filtered) | `Hemou:Retrieval:GraphRag:{Enabled, DefaultMaxDepth, MaxExpandedChunks}` | Testcontainers integration tests: US-7 `OrderCreated` downstream traversal returns `billing-service` and `notification-worker` with evidence locators; cyclic graph (`A -> B -> A`) terminates cleanly; restricted repo node/edge is invisible and does not leak transitive existence to unauthorized users | **Flag (>5 files / >200 lines):** recursive CTE queries + GraphRAG expander + API endpoints |
| **C4** | Angular Impact / Blast-Radius Explorer UI (`FR-DEV-4`, US-7) | `web/src/app/features/graph/`, `web/src/app/features/chat/` | `ImpactExplorerComponent` (node search, upstream/downstream/both toggle, depth slider, interactive dependency graph via Cytoscape.js or Mermaid, clickable edge evidence drawer linking to exact code file/line or API contract); chat inline link opening Impact Explorer pre-focused on a cited service/event | — | Angular unit tests + Playwright e2e smoke test for **US-7** ("Which services break if I change `OrderCreated`?" → cited answer + Impact Explorer view) | **Flag (>5 files / >200 lines):** graph visualization + evidence drawer + Playwright US-7 e2e |
| **C5** | Final `v1.0.0` evaluation dataset, ADR & portfolio release polish (`PG-1`–`PG-8`) | `eval/golden-dataset.json`, `docs/`, `README.md`, `CHANGELOG.md` | Add US-7 blast-radius questions to `eval/golden-dataset.json`; ADR `0014-postgres-service-graph-and-graphrag.md`; finalize `README.md` (full architecture diagram, US-1–US-7 demo table, screenshots/GIFs), `docs/configuration.md`, `docs/security.md`, `CHANGELOG.md` for `v1.0.0` | — | Full CI suite (unit, Testcontainers, `Hemou.Security.Tests`, `Hemou.Architecture.Tests`, Playwright e2e, eval smoke test) green | Within budget (eval + docs) |

---

## 4. Domain design

| Aspect | M10 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `SoftwareKnowledge` (`ServiceGraph` nodes/edges + static extractors), `Retrieval` (`IGraphRagExpander` + `IQueryRouter` impact intent) |
| **Aggregates & invariants** | **`ServiceGraphSlice`** (`SoftwareKnowledge`): per-repository atomic subgraph replaced cleanly on repo sync; no duplicate `(FromNodeId, ToNodeId, EdgeKind, RepositoryId)`; every node/edge inherits its source `Repository.AccessControlList`; cyclic references allowed in data but cycle-guarded in traversal. |
| **Value objects** | `GraphNodeId`, `GraphEdgeId`, `NodeKind`, `EdgeKind`, `EvidenceLocator` (`RepositoryId`, `FilePath`, `LineRange`), `BlastRadiusResult`. |
| **Domain & integration events** | Domain event: `ServiceGraphUpdated` (`SoftwareKnowledge`). |
| **Commands / Queries (Mediator)** | Commands: `RebuildRepositoryGraphCommand` (triggered on `RepositorySynced` / `ApiContractIndexed`). Queries (Dapper read side): `SearchGraphNodesQuery`, `GetBlastRadiusQuery`, `GetGraphNeighborhoodQuery`. |
| **Repositories (EF Core write)** | `IServiceGraphRepository`. |
| **Context boundary rules** | `Retrieval` queries the service graph exclusively through `IGraphRagExpander` / Application read contracts—never through `SoftwareKnowledge` domain types or write repositories. Enforced by `Hemou.Architecture.Tests`. |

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
    PR --> TAG[Release tag v1.0.0]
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
| **AC-M10-1** | **Given** the 3 synthetic sample repos (`order-service`, `billing-service`, `notification-worker`) with OpenAPI, AsyncAPI (`OrderCreated`), and `docker-compose.yml`, **When** synced, **Then** `graph_nodes` and `graph_edges` contain the services, endpoints, `OrderCreated` topic, and `Publishes`/`Consumes`/`Calls` edges with exact file/line `EvidenceLocator`s. | `FR-DEV-4` | Unit, integration (Testcontainers) |
| **AC-M10-2** | **Given** the **US-7** query *"Which services break if I change the `OrderCreated` event schema?"*, **When** processed via `IQueryRouter` + `IGraphRagExpander`, **Then** Hemou traverses downstream edges cleanly (including terminating on cyclic graphs up to `MaxTraversalDepth`) and returns `billing-service` and `notification-worker` with exact code and AsyncAPI citations. | `FR-DEV-4`, `FR-RET-5` (US-7) | Integration (Testcontainers), eval, e2e (Playwright) |
| **AC-M10-3** | **Given** a downstream consumer service in a restricted repository (`allowed_principals = ["group:secret-team"]`) and a user outside that group running a blast-radius query on `OrderCreated`, **When** recursive CTE traversal executes, **Then** the restricted node and edge are filtered out at every hop with zero existence leak, and `Hemou.Architecture.Tests` passes. | `FR-DEV-4`, `QA-2`, `NFR-MAINT-1` | Security tests, architecture tests |
| **AC-M10-4** | **Given** a developer opening the Angular **Impact Explorer**, **When** selecting `OrderCreated`, toggling upstream/downstream/both, and clicking an edge, **Then** the dependency graph renders cleanly and displays the exact file/line or contract evidence. | `FR-DEV-4` (US-7) | Angular unit, e2e (Playwright), demo |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Filtering ACLs only on the final result set instead of inside every recursive CTE hop | Unauthorized user discovers hidden intermediate services or transitive links (existence leak) | Apply `allowed_principals` overlap check inside both the anchor and recursive member of the CTE |
| Recursive CTE without cycle tracking (`ARRAY` path check) or `MaxTraversalDepth` | Infinite query loop on circular service dependencies (`A -> B -> A`) | Track visited `node_id` array in the CTE (`NOT (e.to_node_id = ANY(path))`) and cap depth at `MaxTraversalDepth` |
| Leaving stale graph edges behind when a repo removes an event consumer | False positives in blast-radius reports | Atomically replace all `graph_edges` owned by `repository_id` inside `RebuildRepositoryGraphCommand` |
| Inventing edges via unverified LLM guessing without file/line evidence | Hallucinated service dependencies erode developer trust | Every `GraphEdge` must carry a deterministic `EvidenceLocator` (`file_path`, `line_range`) from AST, contract, or manifest extraction |

---

## 8. Demo script and portfolio artifacts

- **Demo script (US-7 + full `v1.0.0` showcase):**
  1. Ask Hemou in chat: *"Which services break if I change the `OrderCreated` event schema?"* → inspect the blast-radius answer citing `order-events.yaml`, `billing-service`, and `notification-worker`.
  2. Click **Open in Impact Explorer** → interactively inspect upstream/downstream graph and click edges to view exact code/contract evidence.
  3. Sign in as a user without access to a restricted service repo → repeat query and confirm zero leakage.
- **Portfolio artifacts (`v1.0.0`):**
  - Animated GIF / screenshots of US-7 Impact Explorer and blast-radius chat answer.
  - Complete `README.md`, `CHANGELOG.md`, `docs/adr/0014-postgres-service-graph-and-graphrag.md`, and `v1.0.0` GitHub Release.

---

## 9. Risks and open questions

- **Cross-repo canonical node matching:** `order-service` publishing `order.created` in AsyncAPI and `notification-worker` consuming `order.created` in Python must normalize to the same `canonical_key` (e.g. `event:order.created`). Standardize canonical key naming conventions (`service:<name>`, `event:<topic>`, `endpoint:<method>:<path>`, `schema:<name>`) in `Hemou.Domain/SoftwareKnowledge`.

---

## 10. Effort estimate

- **Estimated effort:** 24–32 hours (~3–4 weeks at 6–10 hours/week).
- **Expected file count:** ~26–34 production files (`ServiceGraph` domain/extractors/EF repo, recursive CTE queries, `IGraphRagExpander`, API endpoints, Angular Impact Explorer) and ~16–20 test files (including US-7 Playwright e2e & eval cases).

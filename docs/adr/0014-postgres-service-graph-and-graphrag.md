# ADR 0014: Postgres Service Dependency Graph and GraphRAG

- **Status:** Accepted
- **Date:** 2026-12-02
- **Milestone:** M10 (`v0.11.0`)

## Context

M9 indexes code and API/event contracts, but it cannot answer multi-hop impact questions such as US-7: *"Which services break if I change the `OrderPlaced` event schema?"* (`FR-DEV-4`, `FR-RET-5`). Answering them requires a service dependency graph that is extracted statically from synced repositories (contracts, client code, manifests) and traversed at query time. M10 must:

- give every service, endpoint, channel, event, schema, and datastore a stable identity across repositories, so that a publisher in one repository and its consumers in others meet on the same node;
- keep each repository's contribution separate, so re-syncing or removing one repository never disturbs another;
- enforce ACLs at the start node and at **every hop**, so hidden intermediate services and transitive paths never leak;
- bound traversal work (depth, nodes, edges, time) and terminate on cycles;
- feed the traversal into chat retrieval without overstating static analysis as guaranteed runtime breakage.

## Decisions

### 1. Postgres Recursive CTEs, Not Apache AGE or a Graph Database
- The graph lives in four `software_knowledge` tables (migrations `0018_service_graph_schema.sql`, `0019_service_graph_traversal_and_slices.sql`): `service_nodes`, `node_assertions`, `graph_edges`, and `graph_slices`.
- Traversal is a plain Dapper `WITH RECURSIVE` query in `PostgresServiceGraphReadService`. No extension is installed.
- Reasons:
  - **Managed Postgres compatibility:** Apache AGE is an extension that several managed offerings (for example Neon and Amazon RDS) do not provide, while recursive CTEs run on any PostgreSQL. The deployment stays on a single standard Postgres image.
  - **ACL in SQL:** the visibility predicates (`allowed_principals && @Principals`, the live repository ACL, an authorized assertion on the target node) are ordinary relational joins inside each recursive step. Cypher in AGE would need the same predicates re-expressed per hop with weaker indexing (no GIN array overlap on properties).
  - **Scale fits:** static graphs of a few thousand nodes per installation, depth ≤ 8, and bounded expansion do not need a dedicated graph engine.
- `IServiceGraphRepository` (write) and `IServiceGraphReadService` (read) keep storage swappable if the graph outgrows Postgres.

### 2. Canonical Identity Separated from Repository-Owned Assertions
- `service_nodes` holds only the canonical identity (`canonical_key` unique, `node_kind`). Canonical keys (`CanonicalNodeKey`) follow exact per-kind rules:
  - `service:{org}/{app}` (lowercased slug; `{org}` from `Hemou:CodeKnowledge:Graph:Organization`, repository/compose/host aliases mapped through `ServiceAliases`);
  - `endpoint:http:{org}/{app}:{METHOD} {route}` with path parameters, numeric, and GUID segments normalized to `{}`;
  - `endpoint:grpc:{package.Service}/{Method}`;
  - `channel:{protocol}:{scope}/{address}` and `event:{protocol}:{scope}/{address}#{MessageName}` (scope = broker `host[:port]` with only the host lowercased and any `userinfo@` credentials discarded, plus the case-sensitive AsyncAPI 3 `pathname`/vhost or the AsyncAPI 2 URL path, percent-encoded as `%2F{path}` so it never contains the scope/address `/`, or `default`; port and vhost are preserved so distinct brokers or vhosts on one host never collapse onto one channel/event node);
  - `schema:{namespace}/{Name}@{version}` (`unversioned` when absent), `datastore:{engine}/{name}`;
  - `unresolved:{kind}:{raw}` for targets that cannot be identified.
- Meaningful case (routes, addresses, message/schema names, versions) is preserved. Nodes merge **only** on an identical key or a configured alias, never on fuzzy name similarity.
- Everything a user can see about a node (display name, aliases, metadata, provenance, confidence) comes from `node_assertions`, which are owned by `(repository_id, commit_sha)` and carry their own `allowed_principals` and `acl_version`. A node without an assertion visible to the caller is invisible, even if its canonical row exists.

### 3. Repository Graph Slice as the Write Aggregate
- `RepositoryGraphSlice` (Domain) is the consistency boundary for writes: one repository at one commit. It keeps one assertion per canonical key (`declared` > `inferred` > `unresolved`, then higher confidence) and one edge per `(from, to, kind, protocol)` (higher confidence, then stronger provenance), drops self-loops, and adds the ownership assertions an endpoint needs.
- `RebuildRepositoryGraphSliceCommand` runs after every repository/contract sync (including ACL-only syncs) and rebuilds the **whole** slice from the four extractors: `AsyncApiGraphExtractor`, `OpenApiAndHttpGraphExtractor`, `GrpcGraphExtractor`, and `ManifestAndDbGraphExtractor`.
- `DapperServiceGraphRepository` writes a slice under a per-repository `pg_advisory_xact_lock`. It deletes and re-inserts only that repository's assertions and edges, and records the slice in `graph_slices` with a monotonic `acl_version`:
  - a write whose `acl_version` is older than the stored slice is skipped (`SkippedStale`);
  - removing a repository leaves a tombstone (`is_deleted = true`), and only a strictly newer `acl_version` can resurrect the slice.
- Every edge stores `edge_kind` (`Calls`, `Publishes`, `Consumes`, `OwnsEndpoint`, `OwnsSchema`, `UsesPayloadSchema`, `ReadsWrites`), `protocol` (`http`, `grpc`, `amqp`, `kafka`, `sql`, `other`), provenance, confidence, and a commit-pinned `EvidenceLocator` (repository, path, line range, commit SHA). Edges are unique per `(from, to, kind, protocol, repository)`.

### 4. Edge Direction, Bounded Traversal, and Per-Hop ACL
- An edge `from → to` reads "`from` depends on / interacts toward `to`". **Downstream** follows `from → to`. **Upstream** (impact / blast radius) follows `to → from`. **Both** combines them.
- Each recursive step requires, for the edge being followed:
  - `graph_edges.allowed_principals` overlaps the caller's principals;
  - the owning repository's **live** ACL still admits the caller;
  - the target node has at least one assertion visible to the caller.
  An unauthorized intermediate node therefore stops the walk; nothing beyond it is reachable or counted (zero transitive existence leak).
- A path array marks cycle-closing edges and stops expanding them. Requested depth is clamped to `MaxTraversalDepth`. The query uses `LIMIT MaxExpandedEdges + 1`, results are capped at `MaxExpandedNodes`, and a transaction-local `statement_timeout` (`QueryTimeoutSeconds`) cancels runaway walks. When any bound is hit, the result is returned with `truncated = true` and a `truncationReason` of `depth`, `nodes`, `edges`, or `timeout`.
- Edge evidence (`GET /api/graph/edges/{id}/evidence`) is read from the immutable snapshot at the **edge's own commit**. If that snapshot is gone, the edge is returned with `stale = true` and no snippet, never with text from another commit.

### 5. GraphRAG Expansion, Fusion, and Framing
- `RuleAndLlmQueryRouter` adds `RoutingReason.ImpactIntent` (`blast radius`, `what breaks if`, `who consumes`, `potentially affected`, `upstream/downstream of`, …). Impact questions keep the normal `code`/`api_specs` hybrid branches.
- `IGraphRagExpander` (Retrieval) depends **only** on `IServiceGraphReadService`. `Hemou.Architecture.Tests` (`BoundedContextIsolationTests`) enforces that Retrieval never depends on the graph domain, the graph application internals, or SoftwareKnowledge infrastructure. It extracts seed terms (backticks, dotted names, PascalCase, kebab-case; up to `MaxSeeds`) and resolves exactly one authorized seed. Unknown seeds yield no graph contribution; ambiguous seeds fall back to plain hybrid search.
- Authorized edges (up to `MaxExpandedChunks`) become commit-pinned evidence hits. They are fused with the hybrid candidates as one extra list in **rank-only** RRF (`k = 60`), inside the unchanged 4096-token budget. Authorized graph evidence counts as supporting evidence for abstention.
- Chat frames the result as **"potentially affected services within the indexed snapshot visible to you"**, never as exact breakage. Citation SSE events carry `graphSeedNodeId` so the UI can open the Impact Explorer.
- **Prompt trust boundary:** the system prompt gets only static framing text, with no repository-controlled names. The seed and affected-service summary is rendered by `RagPromptBuilder` inside its own nonce-delimited `untrusted_source` block (`service_graph_impact`), and graph fact sentences appear only inside the `retrieved_chunks` evidence block.
- **History re-verification:** graph citations store the edge id as `chunk_id`, and `graphSeedNodeId` is kept in the `message_citations.locator` JSONB (no migration). `CompositeCitationAclVerifier` is registered as `IChunkAclVerifier`. It checks chunks first, then calls `IServiceGraphReadService.FilterAuthorizedEdgeIdsAsync` for the remaining ids, using the same ACL as edge evidence: the edge ACL, the live repository ACL, and visible assertions on both endpoint nodes. Authorized graph answers survive reloads and follow-up turns with their seed. Answers with revoked citations are redacted just like chunk citations.
### 6. Impact Explorer UI
- The Angular Impact Explorer renders the authorized neighborhood with **Cytoscape.js** (MIT), lazy-loaded with the graph feature route so it does not grow the initial bundle. It shows provenance/confidence badges, a truncation banner, the framing copy, and an evidence drawer. The depth slider is clamped to `GET /api/graph/limits`.

## Deviations from the M10 Specification

- **Aggregate naming and repository technology:** the spec names a `ServiceNode` aggregate root, `IServiceNodeRepository`, `EfServiceNodeRepository`, and `ProvenanceKind`. The implementation uses `RepositoryGraphSlice` as the write aggregate, canonical `service_nodes` rows as identity only, a Dapper `DapperServiceGraphRepository` behind `IServiceGraphRepository`, and `GraphProvenance`. The repository is the real ownership and consistency boundary (per-repo replace, ACL version, tombstone). A shared `ServiceNode` root would make every repository's sync contend on popular shared nodes. Set-based delete/insert under an advisory lock is simpler and faster in Dapper than EF change tracking.
- **Configuration layout:** the spec lists `Hemou:Retrieval:GraphRag:{ServerMaxDepth, MaxExpandedNodes, MaxExpandedEdges, QueryTimeoutSeconds}`. Server caps are single-sourced in `Hemou:CodeKnowledge:Graph` and enforced by the read service, which GraphRAG must go through. `Hemou:Retrieval:GraphRag` keeps only `Enabled`, `DefaultMaxDepth`, `MaxSeeds`, and `MaxExpandedChunks`.
- **No `ServiceGraphUpdated` event:** the spec lists a `ServiceGraphUpdated` domain event. Retrieval reads the graph live through `IServiceGraphReadService` and keeps no projection of it, so the event would have no consumer and was not introduced.
- **Orphan canonical nodes are not garbage-collected:** a `service_nodes` row whose last assertion was removed remains. It is invisible to every caller (no authorized assertion) and is reused if the key reappears.

## Consequences

- **Positive:**
  - US-7 impact questions are answered with commit-pinned contract and code citations across repositories.
  - Hidden intermediate services cannot be inferred from traversal results, counts, or truncation flags.
  - One Postgres image, no extension, and ACL predicates reused from M8/M9 patterns.
  - Per-repository rebuilds are idempotent, ordered by `acl_version`, and isolated from other repositories.
- **Negative / Trade-offs:**
  - Static extraction misses dynamic or unindexed callers, so answers are explicitly framed as "potentially affected".
  - Very large or highly connected graphs are truncated rather than fully explored. Operators can raise caps within validated limits.
  - Full-slice rebuilds re-run all extractors on every sync, which is cheap at sample scale but linear in repository size.
  - Orphan canonical rows accumulate until a future cleanup job.
  - A contract that the M9 parser rejects (for example `order-api.yaml`, see M10 known issue in `docs/assumptions-and-decisions.md`) contributes no endpoint nodes. Callers still produce inferred endpoint assertions.

## Alternatives Considered

- **Apache AGE (openCypher in Postgres):** rejected because of the extension dependency, its limited availability on managed Postgres, and the need to re-express relational ACL predicates per hop.
- **Neo4j or another external graph database:** rejected because a second datastore would need its own ACL synchronization, backup, and licensing review for a graph of this size.
- **One `ServiceNode` aggregate with outgoing edges:** rejected because repository-owned writes would contend on shared nodes and complicate per-repository removal.
- **Filtering ACLs on the final result set only:** rejected because intermediate nodes and paths would leak through reachability.
- **Score-normalized fusion of graph evidence:** rejected because graph hits have no vector/FTS scores; rank-only RRF keeps fusion consistent with ADR 0013.

# M10 Prep Digest — Service Dependency Graph & GraphRAG (`v0.11.0`)

**Spec:** `docs/milestones/M010-service-graph-graphrag.md` | **Domain Model:** `docs/domain-model.md`
**Branch:** `feature/m10-service-graph-graphrag` (branched from verified M9 HEAD)
**Primary PRD IDs (1):** `FR-DEV-4` (intermediate release `v0.11.0`; final `v1.0.0` sign-off is M11)
**Extensions:** `FR-RET-5` (impact intent), `FR-EVAL-1`/`FR-EVAL-2` (US-7 `OrderPlaced` blast-radius eval)
**User Stories:** **US-7** ("Which services are potentially affected if I change the `OrderPlaced` event schema?")
**Audit Depth:** Light (escalate on red)

---

## 1. Recommended 2-Phase Split (≤3–4 Opus Turns)

| Phase | Spec Commits | Scope & Core Deliverables | Key Gate Checks |
| :---: | :---: | :--- | :--- |
| **Phase A** | **C1, C2, C3** | DbUp migrations separating canonical identity from repo-owned assertions: `service_nodes`, `node_assertions` (per repo + commit + provenance `declared`/`inferred`/`unresolved` + confidence + GIN ACL), `graph_edges` (edge kinds `Calls`/`Publishes`/`Consumes`/`OwnsEndpoint`/`OwnsSchema`/`UsesPayloadSchema`/`ReadsWrites`, protocols `http`/`grpc`/`amqp`/`kafka`/`sql`, commit-pinned `EvidenceLocator`, GIN ACL); `ServiceNode` aggregate (exact per-kind canonical keys, merges only on explicit evidence/aliases, re-sync/delete touches only that repo's assertions/edges); 4 extractors (`AsyncApi`, `OpenApiAndHttp`, **`GrpcGraphExtractor`**, `ManifestAndDb`); Dapper **Postgres recursive CTEs** (NOT Apache AGE) behind `SoftwareKnowledge`'s public `IServiceGraphReadService` (cycle-safe, depth-clamped, bounded expanded nodes/edges/time + `truncated` flag, **per-hop ACL checks on assertions, edges, and evidence**); `IGraphRagExpander` in `Retrieval` (authorized seed disambiguation + hybrid fallback/abstention, same-commit evidence, rank-only RRF fusion within 4096-token budget); `/api/graph/nodes` & `/impact` | `dotnet build -warnaserror`, `Hemou.Architecture.Tests` (`Retrieval` reads graph ONLY via `IServiceGraphReadService`), HTTP/gRPC/messaging/DB impact tests, **hidden intermediate node** zero-leak test, high-fan-out truncation test, US-7 `OrderPlaced` + schema-start traversal tests |
| **Phase B** | **C4, C5 + assumptions** | Angular `ImpactExplorerComponent` (Cytoscape.js/Mermaid MIT, upstream/downstream/both, depth slider clamped to server max, provenance badges, truncation banner, framing copy **"potentially affected services within the indexed snapshot visible to you"** — never "exact breakage", clickable commit-pinned evidence drawer) + chat link; US-7 `OrderPlaced` + negative cases in `eval/golden-dataset.json`, ADR `0014`, docs (`v0.11.0`), `docs/assumptions-and-decisions.md` | Full `dotnet test`, `ng lint/test/build`, Playwright US-7 e2e smoke test |

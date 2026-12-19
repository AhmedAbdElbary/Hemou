# ADR 0013: API Contract Indexing and Automatic Query Routing

- **Status:** Accepted
- **Date:** 2026-12-02
- **Milestone:** M9 (`v0.10.0`)

## Context

M8 indexed source code under a `code` Retrieval profile and asked users to pick `Docs` or `Code` manually in chat. Track B questions often span machine-readable API/event contracts and the code that implements them. One example is *"What payload does `POST /api/v1/orders` expect and which C# handler validates it?"* (`FR-DEV-3`, `FR-RET-4`, `FR-CHAT-2`). M9 must:

- parse OpenAPI, AsyncAPI, and Protobuf contracts from untrusted repositories without network access or file disclosure;
- report authentication requirements accurately;
- route each question to the right combination of `docs`, `code`, and `api_specs` indexes while enforcing ACLs on every index.

## Decisions

### 1. Pinned, Permissively Licensed Contract Parsers
- **OpenAPI 3.0/3.1 (YAML/JSON):** `Microsoft.OpenApi` v2 + `Microsoft.OpenApi.YamlReader` (MIT). Swagger 2.0 is out of scope unless it is explicitly converted.
- **AsyncAPI 2.x/3.x:** `ByteBard.AsyncAPI.NET.Readers` (Apache-2.0). This includes AsyncAPI 3 `operations` with `send`/`receive` actions.
- **Protobuf:** `protobuf-net.Reflection` (Apache-2.0) parses `.proto` source. `Google.Protobuf` is a runtime, not a source parser.
- Exact package versions are pinned and verified by tests before adoption.
- Contract files are detected by content, not location (`openapi:`/`asyncapi:` roots or `.proto` extension). Contracts can therefore live anywhere in a synced repository.

### 2. Immutable-Snapshot `$ref` / Import Sandbox
- `ImmutableSnapshotRefResolver` resolves `$ref` targets and `.proto` imports **only** from the immutable repository snapshot bundle of the commit being indexed. It rejects:
  - absolute paths;
  - every URI scheme, including `http:`, `https:`, and `file:`;
  - UNC/network paths;
  - symlinks/junctions that escape the bundle.
- Limits on referenced-file count, total bytes, expanded nodes, schema depth, and wall-clock time bound recursive or circular expansion.
- Repository-only resolution is the SSRF and local-file-disclosure control. Contract parsing never performs network I/O.

### 3. `unknown` Is Never `anonymous`
- `EffectiveAuthRequirement` has three kinds:
  - `requirements`: OR-alternatives of AND-combined scheme requirements with scopes, resolved through root inheritance and operation overrides;
  - `anonymous`: only an explicit empty `security: []` override;
  - `unknown`: no security is declared anywhere.
- Missing declarations map to `unknown` and are never treated as public. The API (`effectiveAuth.kind`) and the Angular API Contracts page carry this distinction through. The page renders "Unknown (not declared)" and "Anonymous (explicit)" differently.
- `SecuritySchemeDefinition` covers `apiKey`, `http` basic/bearer, `oauth2` (with scopes), `openIdConnect`, and `mutualTLS`.

### 4. `api_specs` Index Profile with `simple` FTS
- Retrieval activates a third profile, `api_specs`. It produces one chunk per HTTP operation, AsyncAPI channel/operation, RPC method, or message schema.
- It uses the `simple` full-text configuration, so HTTP paths (`/api/v1/orders/{id}`), topics (`order.created`), and Protobuf names (`ChargeRequest`) are not stemmed. It has its own embedding model and dimensions.
- `SoftwareKnowledge` publishes `ApiContractIndexedV1`, `ApiContractRemovedV1`, and `ApiContractAclChangedV1` through the M6 transactional outbox. An idempotent Retrieval consumer applies them, copying contract ACLs onto every chunk. ACL-only changes cause no re-embedding.

### 5. Deterministic-First `IQueryRouter` (LLM Off by Default)
- `RuleAndLlmQueryRouter` builds a `QueryRoutingPlan` from manual scopes and deterministic rules, recording a `RoutingReason`. Manual scopes (`docs`/`code`/`api_specs` sent as chat `scopes`) always win. Otherwise the rules match:
  - API intent: HTTP verbs + paths, `endpoint`, `payload`;
  - event intent: topics, `publish`/`subscribe`;
  - RPC intent: `proto`, `grpc`, `rpc`;
  - code intent: identifiers, `class`, `handler`, file extensions;
  - structured metadata.
- LLM classification (`Hemou:Retrieval:Router:EnableLlmClassification`) is **off by default**. When enabled, it is bounded by a timeout and only refines ambiguous queries. Timeouts and errors fall back deterministically to the configured default profiles.
- In chat, `Auto (Router)` is the default scope. Users can multi-select `Docs`, `Code`, and `API Specs` to override routing. The legacy M8 `mode` field is still accepted.

### 6. Per-Profile Embeddings, Rank-Only RRF, and ACL Pre-Filter per Branch
- Each routed profile runs as an independent hybrid-search branch with its own embedding model, dimensions, and FTS configuration. Branches run with bounded concurrency (`MaxConcurrentBranches`) and a per-profile candidate limit.
- Every branch applies the caller's ACL in SQL **before** ranking, so no unauthorized candidate reaches fusion or the prompt.
- Branches are fused with **rank-only** Reciprocal Rank Fusion (`k = 60`). Raw scores from different embedding spaces and FTS configurations are not comparable and are never mixed. Cross-encoder reranking stays inside each branch.
- Citations carry their `indexProfile`. API citations also carry an `api` locator (`contractId`, `relativePath`, `commitSha`, operation identifier/kind, method/direction, path/topic). The UI shows profile badges and links API citations to `/contracts/{id}`.

## Consequences

- **Positive:**
  - Cross-index questions are answered with citations from both contracts and code.
  - Malicious `$ref`/import graphs cannot reach the network or read outside the snapshot.
  - Undeclared auth is never presented as public.
  - Routing is reproducible and testable offline because the default configuration needs no LLM.
- **Negative / Trade-offs:**
  - Deterministic rules can misroute unusual phrasing. Users can override routing with scope chips, and operators can opt into LLM classification.
  - Three parser dependencies must be kept pinned and reviewed.
  - Rank-only RRF discards score magnitude across profiles.
  - Each profile adds an embedding model and index to operate.
  - A removed contract keeps a tombstone row in `retrieval.api_contract_acls` (`is_deleted = true`, ACL version monotonic). A delayed index event at the same or an older ACL version therefore cannot resurrect revoked content (M9-A22).
- **Validation evidence and limits:**
  - `docs/benchmarks/m9-router-benchmark.md` measured a p95 of 386.6 ms for the 3-profile fallback search over 9k chunks, with fake query embeddings (model inference excluded), and a test-process working set of 147 MB. It did **not** measure real-model CPU TTFT or full multi-container RAM.
  - The Coordinator accepted the 4.8 GB CPU-only hardware scope (M9-A21). Real Ollama TTFT was already measured in M7 at 3.52 s warm CPU p95. Full multi-container RAM and the 500-user load benchmark will be verified in the M11 JMeter run.
  - Parser resource bounds are enforced explicitly and covered by security tests: YAML alias expansion is pre-scanned against `MaxExpandedNodes`, protobuf nested-message depth is capped by `MaxSchemaDepth`, and parser loops check cooperative cancellation and timeout (M9-A23).

## Alternatives Considered

- **Treating missing security as anonymous (OpenAPI's literal default):** Rejected. Missing declarations are usually omissions, and showing them as public is a security-relevant misstatement.
- **Resolving remote `$ref` URLs / a shared filesystem resolver:** Rejected because of SSRF and local-file-disclosure risk.
- **LLM-first routing:** Rejected as the default because of latency, cost, and non-determinism on CPU-only deployments. It is kept as an opt-in refinement.
- **Score-normalized fusion across profiles:** Rejected because scores from different embedding models/dimensions and FTS configurations are not calibrated against each other.
- **Indexing contracts as plain `code` chunks:** Rejected because it loses the operation/channel structure, schemas, and effective-auth semantics needed by the catalog and citations.

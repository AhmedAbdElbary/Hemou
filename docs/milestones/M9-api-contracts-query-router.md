# M9: API Contracts and Query Router

---

## 1. Target

- **Goal and business value:** Index machine-readable API and event contracts (OpenAPI 3.x, AsyncAPI 2.x/3.x, and Protobuf `.proto`) into structured endpoint, event-channel, and schema catalogs under the `api_specs` index profile, and introduce `IQueryRouter` in `Retrieval` so Hemou automatically routes user questions to the right combination of `docs`, `code`, and `api_specs` profiles (with optional manual scope overrides) while strictly enforcing ACLs across every index.
- **User stories covered:** Advances **US-7** (enables answering "Which endpoint or event carries `order_id` and what is its schema?" across repos and docs; service dependency graph & blast-radius traversal complete US-7 in M10).
- **Release tag:** `v0.10.0`
- **In-scope PRD requirement IDs (primary owner — 2 IDs):**
  - Track B API contracts: `FR-DEV-3`
  - Multi-index query routing: `FR-RET-5`
- **Explicit extensions of earlier PRD IDs:**
  - `FT-1`, `FT-5`, `FT-6`: registers `.proto` and OpenAPI/AsyncAPI spec detectors in `FormatRegistry`.
  - `FR-RET-4`: activates the third index profile, `api_specs`, with `simple` FTS configuration (preserving HTTP paths like `/api/v1/orders/{id}`, event topics, and Protobuf message/field names) and one-operation/one-message contract chunking.
  - `FR-EVAL-1`: extends `eval/golden-dataset.json` with Track B code, API contract, and cross-index routing questions.
- **Explicitly out of scope:**
  - Service dependency graph extraction, GraphRAG, and impact/blast-radius explorer UI (M10)
  - Live API gateway runtime discovery (contracts are sourced from Git repos or configured knowledge sources)

---

## 2. Entry criteria and dependencies

| Dependency | Requirement |
| :--- | :--- |
| Earlier milestones | M8 (`v0.9.0`) merged on `develop`: `SoftwareKnowledge` context, `GitRepositoryConnector`, `code` index profile, sample multi-service repos |
| Permissively licensed contract parsers (pinned & verified before adoption) | **OpenAPI:** `Microsoft.OpenApi` v2 + `Microsoft.OpenApi.YamlReader` (MIT; drop legacy 1.x `Microsoft.OpenApi.Readers`; explicit support matrix: OpenAPI 3.0 & 3.1 YAML/JSON — Swagger 2.0 unsupported unless explicitly converted). **AsyncAPI:** `ByteBard.AsyncAPI.NET.Readers` (Apache-2.0; AsyncAPI 2.x and 3.x including AsyncAPI 3 operations and `send`/`receive` actions). **Protobuf:** `protobuf-net.Reflection` (Apache-2.0) as the `.proto` source parser (`Google.Protobuf` is a runtime, not a source parser; apply the same repository-only import sandbox). Pin all exact package versions and test them before adoption |
| Sample contracts | Add synthetic OpenAPI (`order-api.yaml`), AsyncAPI (`order-events.yaml`), and Protobuf (`billing.proto`) specs to `samples/repos/` (including auth-scheme fixtures: `apiKey`, `http` basic/bearer, `oauth2`, `openIdConnect`, `mutualTLS`, inheritance, alternatives, AND-combinations, anonymous overrides, and missing/unknown auth) |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 + DDD rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Database migrations for `api_contracts`, `api_operations`, security schemes & dependency fingerprints | `src/Hemou.Infrastructure/Persistence/Migrations/` | DbUp migrations adding tables: `api_contracts` (id, repository_id nullable, source_name, relative_path, contract_kind [`OpenApi`\|`AsyncApi`\|`Protobuf`], spec_version, title, version, file_hash, **dependency_fingerprint** covering all referenced files, security_schemes_json, allowed_principals, updated_at), `api_operations` (id, api_contract_id, operation_kind [`HttpEndpoint`\|`AsyncChannel`\|`RpcMethod`\|`MessageSchema`], identifier, method_or_direction, path_or_topic, summary, request_schema_json, response_schema_json, **effective_auth_requirements_json** [`unknown` when omitted, never `anonymous`], allowed_principals) | — | Testcontainers migration test verifying tables, foreign keys, and indexes | Within budget (2 migration files) |
| **C2** | `ApiContract` aggregate, sandboxed `$ref`/import resolver & contract parsers (`FR-DEV-3`) | `src/Hemou.Domain/SoftwareKnowledge/`, `src/Hemou.Application/SoftwareKnowledge/`, `src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/` | Domain: `ApiContract` aggregate root (`ApiContractId`, `ContractKind`, `ContractVersion`, `DependencyFingerprint`, `SecuritySchemeDefinition` [`apiKey`, `http` basic/bearer, `oauth2`, `openIdConnect`, `mutualTLS`], `EffectiveAuthRequirement` [inheritance, OR-alternatives, AND-combinations, explicit anonymous override, `unknown` when missing — never `anonymous`], `ApiOperationDescriptor` VOs, `AccessControlList`; invariant: strictly inherits parent `Repository` or `Source` ACL; unique operation identifier per contract), `IApiContractRepository`; Application: contract ingestion orchestration (`SyncRepositoryContractsCommand`, deletion handling, ACL-only sync without re-embedding) emitting versioned integration events (`ApiContractIndexedV1`, `ApiContractRemovedV1`, `ApiContractAclChangedV1`) via the M6 transactional outbox; Infrastructure: `ImmutableSnapshotRefResolver` (resolves `$ref` and `.proto` imports **exclusively** from an immutable repository snapshot bundle; rejects absolute paths, all URI schemes including `file:`, UNC/network paths, and symlinks/junctions escaping the bundle; enforces limits on referenced-file count, total bytes, expanded nodes, schema depth, and wall-clock time), `OpenApiContractParser` (`Microsoft.OpenApi` v2 + `Microsoft.OpenApi.YamlReader` — OpenAPI 3.0/3.1 matrix), `AsyncApiContractParser` (`ByteBard.AsyncAPI.NET.Readers` — AsyncAPI 2.x & 3.x operations/actions), `ProtobufContractParser` (`protobuf-net.Reflection` with identical import sandbox), `EfApiContractRepository` | `Hemou:CodeKnowledge:Contracts:{MaxSchemaDepth, MaxSpecFileBytes, MaxReferencedFiles, MaxTotalReferencedBytes, MaxExpandedNodes, ParseTimeoutSeconds}` | Unit tests: OpenAPI 3.0/3.1, AsyncAPI 2.x/3.x (operations & actions), `.proto` fixtures; `$ref`/import sandbox tests proving **zero network access** and **no reads outside the immutable bundle** (rejects absolute paths, `http:`/`https:`/`file:` URIs, UNC paths, escaping symlinks/junctions, and resource-exhaustion bombs); auth-requirement fixtures (inheritance, alternatives, AND-combos, anonymous override, missing → `unknown`); dependency-fingerprint test (changing a referenced schema triggers re-indexing); deletion & ACL-only sync tests | **Flag (>5 files / >200 lines):** `ApiContract` aggregate + sandboxed resolver + 3 contract parsers + lifecycle orchestration + EF repo |
| **C3** | `api_specs` index profile & idempotent Retrieval outbox consumer (`FR-DEV-3`, `FR-RET-4`) | `src/Hemou.Infrastructure/Retrieval/`, `src/Hemou.Api/` | `Retrieval` idempotent outbox consumer handling `ApiContractIndexedV1`, `ApiContractRemovedV1`, and `ApiContractAclChangedV1` (atomically rebuilding, deleting, or updating ACLs on `api_specs` `ChunkProjection` with consumer dedupe; 1 chunk per endpoint/channel/RPC/message; `simple` FTS; `allowed_principals` copied onto every chunk); API endpoints: `GET /api/contracts` (list/filter by kind, repo, path; ACL-filtered), `GET /api/contracts/{id}` (structured operations, schemas & effective auth requirements, ACL-checked) | `Hemou:Knowledge:IndexProfiles:api_specs:{EmbeddingModel, EmbeddingDimensions, FullTextConfig ('simple'), Chunking:{TargetTokens, MaxTokens, OverlapTokens}}` | Testcontainers integration tests: OpenAPI endpoint `/api/v1/orders/{id}`, AsyncAPI 3 operation, and Protobuf `ChargeRequest` retrieved with ACL enforcement; contract deletion removes chunks; ACL revocation hides chunks & catalog entries without re-embedding; outbox replay is idempotent | Within budget (4–5 prod files) |
| **C4** | Multi-index `IQueryRouter` & cross-profile rank-only RRF fusion (`FR-RET-5`) | `src/Hemou.Application/Retrieval/`, `src/Hemou.Infrastructure/Retrieval/`, `src/Hemou.Application/Conversation/` | Application: `IQueryRouter` port, `QueryRoutingPlan` VO (`TargetProfiles`, `TypedFilters` — preserving M3's structured-metadata routing — `RoutingReason`), `HybridSearchQuery` extended to embed the query with each target profile's own embedding model, apply ACL pre-filtering **before ranking in EVERY branch**, and fuse across profiles using **RRF on ranks only** (never mixing raw similarity scores across models) with profile provenance; Infrastructure: `RuleAndLlmQueryRouter` (deterministic-first rules; **LLM classification OFF by default**; bounded cancellation, concurrency, and candidate limits; safe fallback to all permitted profiles; honors manual overrides) | `Hemou:Retrieval:Router:{EnableLlmClassification (default false), LlmTimeoutSeconds, MaxConcurrentBranches, PerProfileCandidateLimit, DefaultProfiles}` | CI-enforced routing fixture suite asserting BOTH expected profile set AND typed filters (covering M3 structured metadata, ambiguous queries, event intent, manual overrides, fallback, mixed embedding profiles, and pre-ranking ACL enforcement in every branch); CPU benchmark of multi-profile fallback within 4.8 GB RAM against search p95 <500 ms and CPU TTFT <8 s | **Flag (>5 files / >200 lines):** router port + deterministic/optional-LLM router + multi-profile rank-only RRF fusion + benchmark |
| **C5** | Angular API Contracts catalog & Chat scope selector (`FR-DEV-3`, `FR-RET-5`) | `web/src/app/features/contracts/`, `web/src/app/features/chat/` | `ApiContractsComponent` (browse OpenAPI endpoints, AsyncAPI channels, Protobuf RPCs/messages with schema viewer), Chat scope selector chip (`Auto (Router)` / `Docs` / `Code` / `API Specs` / multi-select) + profile badge on citation chips showing which index answered | — | Angular unit tests + Playwright e2e smoke test (query an OpenAPI endpoint in chat with `Auto` routing and view cited contract) | **Flag (>5 files):** contracts catalog + chat scope selector & profile badges |
| **C6** | Sample contracts, extended golden dataset (`FR-EVAL-1`), ADR & docs | `samples/repos/`, `eval/golden-dataset.json`, `docs/`, `README.md` | Add `order-api.yaml`, `order-events.yaml`, `billing.proto` to `samples/repos/`; add ≥15 Track B code/API/routing questions to `eval/golden-dataset.json`; ADR `0013-api-contract-indexing-and-query-routing.md`; updated `docs/configuration.md`, `README.md` | — | Eval smoke test + `Hemou.Architecture.Tests` + CI green | Within budget (samples + eval + docs) |

---

## 4. Domain design

| Aspect | M9 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `SoftwareKnowledge` (`ApiContract` aggregate + parsers), `Retrieval` (`api_specs` index profile + `IQueryRouter` multi-profile routing) |
| **Aggregates & invariants** | **`ApiContract`** (`SoftwareKnowledge`): owns `ApiOperationDescriptor` value objects; unique operation/channel identifier per contract; strictly inherits `Repository` or `Source` `AccessControlList`; malformed contract specs fail safely without wiping prior valid contracts. |
| **Value objects** | `ApiContractId`, `ContractKind` (`OpenApi`, `AsyncApi`, `Protobuf`), `ContractVersion`, `ApiOperationDescriptor`, `QueryRoutingPlan`, `RoutingReason`. |
| **Domain & integration events** | Domain/integration events: `ApiContractIndexed`, `ApiContractRemoved` (`SoftwareKnowledge -> Retrieval`). |
| **Commands / Queries (Mediator)** | Queries (Dapper read side): `ListApiContractsQuery`, `GetApiContractQuery`; extended `HybridSearchQuery` accepting `QueryRoutingPlan` / explicit profile overrides. |
| **Repositories (EF Core write)** | `IApiContractRepository`. |
| **Context boundary rules** | `Retrieval`'s `IQueryRouter` never queries `SoftwareKnowledge` or `Knowledge` domain tables—it routes exclusively across `Retrieval`'s own `IndexProfile` projections (`docs`, `code`, `api_specs`). Enforced by `Hemou.Architecture.Tests`. |

---

## 5. Workflow

### (a) M9 Runtime Flow

```mermaid
flowchart TB
    Q[User Query + Principal + Optional Scope Override] --> R[IQueryRouter: Rules + Optional Bounded LLM]
    R -->|QueryRoutingPlan| P{Target Index Profiles}
    P -->|docs| D[Hybrid Search: docs profile + ACL + Current Rev]
    P -->|code| C[Hybrid Search: code profile + simple FTS + ACL]
    P -->|api_specs| A[Hybrid Search: api_specs profile + simple FTS + ACL]
    D & C & A --> FUSE[Cross-Profile RRF Merge + Profile Provenance]
    FUSE --> CHAT[Conversation: Grounded Answer + Profile-Badged Citations]
```

### (b) Delivery Workflow

```mermaid
flowchart LR
    T[Teacher explains concepts] --> L[Learner hands M9 spec to Implementing Agent]
    L --> B[Agent works on feature/m9-api-contracts-router]
    B --> R[Review session]
    R --> F[Fixes applied]
    F --> PR[PR to develop]
    PR --> TAG[Release tag v0.10.0]
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Learns OpenAPI/AsyncAPI/Protobuf contract parsing, multi-index query routing, and cross-profile RRF score normalization; drives C1–C6 |
| **Teacher / Coordinator** | Explains deterministic-first query routing vs LLM routing latency tradeoffs; audits M9 deliverables |
| **Implementing agent** | Implements C1–C6 on `feature/m9-api-contracts-router` with parser, router, ACL, and e2e tests |
| **Reviewer** | Audits `$ref` cycle protection in OpenAPI/AsyncAPI parsers, cross-profile ACL isolation, and routing fallback behavior |

---

## 6. Acceptance criteria

| AC ID | Given / When / Then | PRD IDs | Verification |
| :--- | :--- | :--- | :--- |
| **AC-M9-1** | **Given** OpenAPI 3.0/3.1, AsyncAPI 2.x/3.x (including AsyncAPI 3 operations/actions), and `.proto` specs in an immutable repository snapshot bundle (including circular `$ref`s, auth-scheme inheritance/OR/AND/anonymous/missing cases, and malicious `$ref`/import attempts using absolute paths, URI schemes including `file:`, UNC paths, and escaping symlinks/junctions), **When** synced, **Then** valid specs parse with pinned packages (`Microsoft.OpenApi` v2 + `Microsoft.OpenApi.YamlReader`, `ByteBard.AsyncAPI.NET.Readers`, `protobuf-net.Reflection`), effective auth requirements are preserved (missing → `"unknown"`, never `"anonymous"`), malicious refs/imports are rejected with zero network access and zero reads outside the bundle, and resource limits prevent exhaustion. | `FR-DEV-3`, `FR-RET-4` | Unit, integration (Testcontainers — security) |
| **AC-M9-2** | **Given** an indexed contract with external in-repo schema references, **When** (a) a referenced schema file changes, (b) the contract is deleted, or (c) only the repository ACL changes (revocation), **Then** (a) the dependency fingerprint triggers re-indexing, (b) deletion removes contract and `api_specs` chunks, (c) ACL-only sync propagates revocation without re-embedding, and all versioned M6 outbox events are consumed idempotently. | `FR-DEV-3`, `QA-2` | Integration (Testcontainers — lifecycle & security) |
| **AC-M9-3** | **Given** the CI-enforced routing fixture suite covering M3 structured metadata queries, ambiguous queries, event intent, manual overrides, fallback, and mixed embedding profiles, **When** routed by `IQueryRouter` (deterministic-first with LLM classification OFF by default), **Then** each fixture matches BOTH its expected profile set AND typed filters, each profile embeds the query with its own model, fusion uses RRF on ranks only, ACL pre-filtering executes before ranking in EVERY branch (0 leaks on restricted contracts), CI fails on routing regression, and the multi-profile fallback benchmark stays within 4.8 GB RAM, search p95 <500 ms, and CPU TTFT <8 s. | `FR-RET-5`, `QA-2`, `NFR-MAINT-1` | Unit (CI gate), integration (Testcontainers), CPU benchmark, architecture tests |
| **AC-M9-4** | **Given** a developer using the Angular UI, **When** browsing **API Contracts** or switching the chat scope selector between `Auto`, `Docs`, `Code`, and `API Specs`, **Then** structured endpoints/schemas and effective auth requirements render accurately and chat citations display their source profile badge. | `FR-DEV-3`, `FR-RET-5` | Angular unit, e2e (Playwright), demo |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Unbounded recursive `$ref` or `.proto` import expansion | Stack overflow, memory exhaustion, or CPU denial of service | Enforce limits on referenced-file count, total bytes, expanded nodes, schema depth, and wall-clock time; track visited `$ref` pointers (cycle and depth limits protect against resource exhaustion) |
| Resolving external `$ref` URIs or paths outside the repository snapshot | Server-Side Request Forgery (SSRF) or local file disclosure | Resolve refs and `.proto` imports **exclusively** from an immutable repository snapshot bundle; reject absolute paths, all URI schemes (including `file:`), UNC/network paths, and escaping symlinks/junctions (repository-only resolution is what prevents SSRF) |
| Treating omitted OpenAPI/AsyncAPI security blocks as anonymous | Misleading security audit reports showing protected endpoints as public | Distinguish explicit empty-requirement anonymous overrides from omitted/missing security metadata; represent missing info as `"unknown"`, never `"anonymous"` |
| LLM query router adding >2s latency on every chat turn on 4.8 GB CPU Docker | Poor TTFT and timeouts | Keep LLM classification **OFF by default** (deterministic-first); enforce cancellation, concurrency, and candidate limits; embed each profile with its own model and fuse via rank-only RRF |
| Merging scores across `docs`, `code`, and `api_specs` without per-profile ACL pre-filtering | Cross-index ACL leakage | Apply the exact same principal-overlap pre-filter before ranking in EVERY profile branch inside `HybridSearchQuery` |

---

## 8. Demo script and portfolio artifacts

- **Demo script:**
  1. Sync `samples/repos/` containing `order-api.yaml`, `order-events.yaml`, and `billing.proto`.
  2. Open **API Contracts** view → inspect `POST /api/v1/orders` schema and `order.created` AsyncAPI event.
  3. Ask in chat (scope `Auto`): *"What payload does `POST /api/v1/orders` expect and which C# handler validates it?"* → show `IQueryRouter` hitting `api_specs` + `code` and returning profile-badged citations from both.
- **Portfolio artifacts:**
  - Screenshots of API Contracts catalog and multi-profile cited chat answer.
  - `docs/adr/0013-api-contract-indexing-and-query-routing.md`, extended `eval/golden-dataset.json`, updated `README.md`.

---

## 9. Risks and open questions

- **External `$ref` files across directories:** OpenAPI specs sometimes split schemas across sibling `.yaml` files within the same repository. Support relative in-repo `$ref` resolution (validated to stay inside the repo root—no path traversal) while strictly forbidding remote HTTP/HTTPS `$ref` fetches.

---

## 10. Effort estimate

- **Estimated effort:** 20–28 hours (~2.5–3.5 weeks at 6–10 hours/week).
- **Expected file count:** ~24–32 production files (`ApiContract` aggregate, 3 contract parsers, `api_specs` projection, `IQueryRouter`, API endpoints, Angular contracts catalog & chat scope selector) and ~14–18 test files.

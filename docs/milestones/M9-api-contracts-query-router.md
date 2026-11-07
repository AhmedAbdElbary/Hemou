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
| Permissively licensed contract parsers | `Microsoft.OpenApi.Readers` (MIT) for OpenAPI 3.x YAML/JSON; YAML/JSON parser + AsyncAPI 2.x/3.x reader; permissive `.proto` syntax parser (e.g. `Google.Protobuf` / MIT parser) |
| Sample contracts | Add synthetic OpenAPI (`order-api.yaml`), AsyncAPI (`order-events.yaml`), and Protobuf (`billing.proto`) specs to `samples/repos/` |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 + DDD rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Database migrations for `api_contracts` and `api_operations` | `src/Hemou.Infrastructure/Persistence/Migrations/` | DbUp migrations adding tables: `api_contracts` (id, repository_id nullable, source_name, relative_path, contract_kind [`OpenApi`\|`AsyncApi`\|`Protobuf`], title, version, file_hash, allowed_principals, updated_at), `api_operations` (id, api_contract_id, operation_kind [`HttpEndpoint`\|`AsyncChannel`\|`RpcMethod`\|`MessageSchema`], identifier, method_or_direction, path_or_topic, summary, request_schema_json, response_schema_json, auth_scopes, allowed_principals) | — | Testcontainers migration test verifying tables, foreign keys, and indexes | Within budget (2 migration files) |
| **C2** | `ApiContract` aggregate & contract parsers (`FR-DEV-3`) | `src/Hemou.Domain/SoftwareKnowledge/`, `src/Hemou.Application/SoftwareKnowledge/`, `src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/` | Domain: `ApiContract` aggregate root (`ApiContractId`, `ContractKind`, `ContractVersion`, `ApiOperationDescriptor` value objects, `AccessControlList`; invariant: strictly inherits parent `Repository` or `Source` ACL; unique operation identifier per contract), domain event `ApiContractIndexed`, `IApiContractRepository`; Infrastructure: `OpenApiContractParser` (paths, methods, operationIds, schemas, security scopes), `AsyncApiContractParser` (channels, publish/subscribe payloads), `ProtobufContractParser` (services, RPCs, messages, fields), `EfApiContractRepository` | `Hemou:CodeKnowledge:Contracts:{MaxSchemaDepth, MaxSpecFileBytes}` | Unit tests parsing OpenAPI 3.x, AsyncAPI 2.x/3.x, and `.proto` fixtures (including invalid/malformed spec error handling without crashing sync) | **Flag (>5 files / >200 lines):** `ApiContract` aggregate + 3 contract parsers + EF repo |
| **C3** | `api_specs` index profile & Retrieval projection (`FR-DEV-3`, `FR-RET-4`) | `src/Hemou.Infrastructure/Retrieval/`, `src/Hemou.Api/` | `Retrieval` handler subscribing to `ApiContractIndexed` to atomically rebuild `api_specs` `ChunkProjection` (1 chunk per endpoint/channel/RPC/message; embedding text: `API title version · METHOD /path or topic · summary · fields`; `fts_config = 'simple'`; `allowed_principals` copied onto every chunk); API endpoints: `GET /api/contracts` (list/filter by kind, repo, path; ACL-filtered), `GET /api/contracts/{id}` (structured operations & schemas, ACL-checked) | `Hemou:Knowledge:IndexProfiles:api_specs:{EmbeddingModel, EmbeddingDimensions, FullTextConfig ('simple'), Chunking:{TargetTokens, MaxTokens, OverlapTokens}}` | Testcontainers integration test verifying OpenAPI endpoint `/api/v1/orders/{id}` and Protobuf message `ChargeRequest` are retrieved cleanly with ACL enforcement | Within budget (4–5 prod files) |
| **C4** | Multi-index `IQueryRouter` & cross-profile result merging (`FR-RET-5`) | `src/Hemou.Application/Retrieval/`, `src/Hemou.Infrastructure/Retrieval/`, `src/Hemou.Application/Conversation/` | Application: `IQueryRouter` port, `QueryRoutingPlan` value object (`TargetProfiles`, `ExtractedFilters`, `RoutingReason`), `HybridSearchQuery` extended to execute across 1..N `TargetProfiles` and fuse results via normalized RRF while tagging each hit with its `IndexProfile` (`docs` / `code` / `api_specs`); Infrastructure: `RuleAndLlmQueryRouter` (fast deterministic signal detector for HTTP paths, symbol identifiers, drawing/spec numbers, plus optional bounded LLM classifier with fallback to all profiles when uncertain; always honors explicit user scope selector) | `Hemou:Retrieval:Router:{EnableLlmClassification, LlmTimeoutSeconds, DefaultProfiles}` | Unit tests for routing accuracy (drawing question → `docs`, method question → `code`, endpoint/event question → `api_specs`, cross-cutting question → multiple profiles, explicit override respected); Testcontainers cross-profile ACL test | **Flag (>5 files / >200 lines):** router port + rule/LLM implementation + multi-profile fusion |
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
| **AC-M9-1** | **Given** OpenAPI 3.x, AsyncAPI 2.x/3.x, and `.proto` specs in the sample repos (including a spec with circular `$ref`s), **When** synced, **Then** endpoints, channels, RPCs, schemas, and auth scopes are parsed into `ApiContract` / `api_operations` without infinite loops and indexed into the `api_specs` profile. | `FR-DEV-3`, `FR-RET-4` | Unit, integration (Testcontainers) |
| **AC-M9-2** | **Given** user questions targeting an engineering drawing (`1234-ME-DWG-001`), a C# symbol (`OrderValidator`), an HTTP endpoint (`POST /api/v1/orders`), and a cross-cutting question spanning code + spec, **When** routed by `IQueryRouter`, **Then** each query routes to the expected profile(s), honors explicit user overrides, and falls back to all permitted profiles if classification is uncertain or times out. | `FR-RET-5` | Unit, integration (Testcontainers) |
| **AC-M9-3** | **Given** a restricted `api_specs` contract (`allowed_principals = ["group:platform-team"]`) and a user outside that group running an `Auto`-routed multi-profile query, **When** results are merged across `docs`, `code`, and `api_specs`, **Then** zero chunks or operations from the restricted contract are returned, and `Hemou.Architecture.Tests` passes. | `FR-DEV-3`, `FR-RET-5`, `QA-2`, `NFR-MAINT-1` | Security tests, architecture tests |
| **AC-M9-4** | **Given** a developer using the Angular UI, **When** browsing **API Contracts** or switching the chat scope selector between `Auto`, `Docs`, `Code`, and `API Specs`, **Then** structured endpoints/schemas render accurately and chat citations display their source profile badge. | `FR-DEV-3`, `FR-RET-5` | Angular unit, e2e (Playwright), demo |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Unbounded recursive `$ref` expansion in OpenAPI / AsyncAPI schemas | Stack overflow or memory exhaustion on circular schemas | Enforce `MaxSchemaDepth` and track visited `$ref` pointers during schema flattening; never resolve external HTTP `$ref` URLs (SSRF risk) |
| Allowing external `$ref` URLs in OpenAPI specs to trigger outbound HTTP fetches | Server-Side Request Forgery (SSRF) against internal network | Disable remote `$ref` resolution in `Microsoft.OpenApi.Readers` — resolve local file/document refs only |
| LLM query router adding >2s latency on every chat turn on 4.8 GB CPU Docker | Poor TTFT and timeouts | Run fast deterministic rules first (handles ≥80% of clear code/API/doc queries in <5ms); make LLM router optional with strict short timeout and safe fallback to all profiles |
| Merging scores across `docs`, `code`, and `api_specs` without per-profile ACL pre-filtering | Cross-index ACL leakage | Apply the exact same SQL `allowed_principals` pre-filter to every profile branch inside `HybridSearchQuery` |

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

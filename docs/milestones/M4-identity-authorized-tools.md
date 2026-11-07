# M4: Identity and Authorized Tools

---

## 1. Target

- **Goal and business value:** Replace the pre-M4 development gate with real OpenID Connect / JWT authentication (Keycloak locally), role-based access control (`Reader`, `Engineer`, `DocumentController`, `Approver`, `Admin`), real user principal ACL enforcement across retrieval, downloads, and reviews, authenticated document upload, a mock internal enterprise API enforcing its own JWT scopes, read-only AI tools that call internal APIs strictly with the signed-in user's token (never a privileged service account), and a one-command demo mode.
- **User stories covered:**
  - Enables authenticated multi-role execution of **US-1** through **US-4** with zero cross-user ACL leaks.
  - Builds the read-only tool and mock internal API foundation required for **US-5** (write approval workflow in M5).
- **Release tag:** `v0.5.0`
- **In-scope PRD requirement IDs (primary owner — 11 IDs):**
  - Identity & access: `FR-ID-1`, `FR-ID-2`, `FR-ID-3`, `FR-ID-4`
  - Tools & integrations: `FR-TOOL-1`, `FR-TOOL-2`, `FR-TOOL-3`, `FR-TOOL-4` (read-only tools in M4; extended in M5 for write tools)
  - Document library upload: `FR-LIB-3` (authenticated upload with type detection feedback & progress)
  - Demo mode & security testing: `PG-8` (one-command demo mode seeding demo users, synthetic corpus, and mock internal API), `QA-2` (security tests proving zero ACL leaks of chunks, citations, or metadata; extended in M5 for write-tool approval tests)
- **Explicit extensions of earlier PRD IDs:**
  - `FR-CHAT-1`: adds typed `tool_call` SSE event.
  - `FR-CHAT-4`: binds conversation ownership strictly to the authenticated OIDC `sub` principal.
  - `FR-ING-2`, `BS-4`, `FR-RET-2`, `FR-DI-8`: retires the M1–M3 `EnableAdminEndpoints` / `DevelopmentPrincipals` dev gate in favor of JWT authentication and RBAC policies on all non-health endpoints.
- **Explicitly out of scope:**
  - Write tools, multi-step pause/resume agent workflows, and human approval gates (M5)
  - Tamper-evident hash-chained audit log and OpenTelemetry dashboards (M6; M4 logs structured tool-call audit events without document content or tokens, wired into the hash-chained log in M6)
  - Admin UI screens for editing ACL overrides or provider configs (M7; M4 supports ACL overrides via Admin API/config)
  - GitHub Models (retired; never used)

---

## 2. Entry criteria and dependencies

| Dependency | Requirement |
| :--- | :--- |
| Earlier milestones | M3 (`v0.4.0`) merged on `develop` with DDD + Clean Architecture layers, `Hemou.Architecture.Tests`, hybrid search, and cited chat |
| Identity provider | Keycloak container added to `docker-compose.yml` with exported demo realm JSON (users for `Reader`, `Engineer`, `DocumentController`, `Approver`, `Admin`, plus groups & client scopes for Hemou and Mock Internal API) |
| Mock Internal API | Standalone lightweight `.NET 10` service (`src/Hemou.MockInternalApi/`) added to `Hemou.slnx` and `docker-compose.yml` serving assets, work orders, and change requests with independent JWT scope validation |
| AI tool-calling model | Local Ollama (`llama3.2:3b` default; `qwen3.5:4b` suggested option for stronger tool calling); optional hosted chat provider via GitHub Copilot SDK through Microsoft Agent Framework (chat only, built-in tools disabled, per-user auth) |
| Frontend OIDC | Angular OIDC/PKCE client library (permissively licensed) in `web/` |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 + DDD rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Keycloak demo realm & Docker Compose integration (`FR-ID-1`, `FR-ID-4`) | `docker-compose.yml`, `infra/keycloak/hemou-realm.json`, `.env.example` | Keycloak service + exported realm defining roles (`Reader`, `Engineer`, `DocumentController`, `Approver`, `Admin`), demo users (one per role + restricted-group test users), OIDC clients (`hemou-web` PKCE public client, `hemou-api`, `hemou-internal-api` audience/scopes) | `HEMOU_KEYCLOAK_*`, `Hemou:Auth:{Authority, Audience, ValidIssuers, RequireHttpsMetadata, RoleClaimType, GroupClaimType}` | Compose startup check verifying realm import & OIDC discovery document | Within budget (3 infra files) |
| **C2** | `Identity & Access` context: JWT validation, RBAC policies & principal resolution (`FR-ID-1`, `FR-ID-2`, `FR-ID-3`) | `src/Hemou.Domain/Identity/`, `src/Hemou.Application/Identity/`, `src/Hemou.Infrastructure/Identity/`, `src/Hemou.Api/` | Domain VOs: `AuthenticatedUser`, `HemouRole`, `AclOverrideRule`; Application ports: `ICurrentUserAccessor` (maps JWT subject, roles, groups → `SharedKernel.Principal` set), `IUserTokenAccessor` (accesses current user's bearer token for pass-through/OBO without ever logging it), `GetCurrentUserProfileQuery`, `UpdateDocumentAclOverrideCommand`; Infrastructure: JWT bearer validation (issuer, audience, signing keys, lifetime), role policies (`RequireReader`, `RequireEngineer`, `RequireDocumentController`, `RequireApprover`, `RequireAdmin`); API: remove pre-M4 `EnableAdminEndpoints` / `DevelopmentPrincipals` gate and enforce auth + RBAC on all endpoints except `/api/health/*` | `Hemou:Auth:*` | API integration tests: unauthenticated → 401, wrong role → 403, expired/wrong-audience token → 401, valid JWT resolves exact `Principal` set; `/api/health/*` remains reachable | **Flag (>5 files / >200 lines):** Identity context + JWT/RBAC wiring across all existing endpoints |
| **C3** | Authenticated document upload (`FR-LIB-3`, `FR-ING-2`) | `src/Hemou.Application/Knowledge/`, `src/Hemou.Infrastructure/Knowledge/`, `src/Hemou.Api/Endpoints/` | Application: `UploadDocumentCommand` + validator (checks role `DocumentController`/`Admin` or authorized upload policy, max size, content sniffing), returns upload tracking ID + detected type/format feedback; Infrastructure: stores bytes in `IBlobStore` and enqueues single-document ingestion job; API: `POST /api/ingestion/uploads` (multipart streaming upload) + progress polling via `GET /api/ingestion/jobs/{id}` | `Hemou:Ingestion:MaxUploadBytes`, `Hemou:Ingestion:UploadDefaultPrincipals` | API & Testcontainers tests: unauthorized role → 403, authorized upload stores L0/L2/L3 and returns type detection feedback, spoofed extension flagged | Within budget (4–5 prod files) |
| **C4** | Mock Internal Enterprise API (`FR-TOOL-1`) | `src/Hemou.MockInternalApi/`, `Hemou.slnx`, `docker-compose.yml` | Standalone `.NET 10` Minimal API with seeded synthetic assets (e.g., pump skid `P-101`), work orders, and change requests; independently validates Keycloak JWT issuer, audience, and scopes (`assets:read`, `workorders:read`, `changerequests:read`, plus write scopes prepared for M5); returns ProblemDetails on 401/403 | `MockInternalApi:Auth:{Authority, Audience}` | API tests proving missing/insufficient JWT scopes are rejected with 403 by the mock internal API itself | **Flag (>5 files):** new standalone service project |
| **C5** | `Workflow` context (read-only tools): registry, schema validation, JWT pass-through & tool execution (`FR-TOOL-2`, `FR-TOOL-3`, `FR-TOOL-4`) | `src/Hemou.Domain/Workflow/`, `src/Hemou.Application/Workflow/`, `src/Hemou.Infrastructure/Workflow/` | Domain VOs: `ToolDefinition` (name, description, JSON schema, `ToolClassification.Read`/`Write`, required scopes), `ToolInvocationResult` (marked untrusted data); Application: `IToolRegistry`, `InvokeReadToolCommand` + validator (rejects any `Write` tool in M4, validates arguments against JSON schema, enforces per-user rate limit and timeout), `ReadToolExecuted` domain event + `ToolInvocationAudited` integration event; Infrastructure: `MockInternalApiClient` (calls Mock Internal API strictly with `IUserTokenAccessor` user bearer token—**never a service account**), read-only tools (`GetAssetDetailsTool`, `ListWorkOrdersTool`, `GetChangeRequestTool`) | `Hemou:Tools:{InternalApiBaseUrl, TimeoutSeconds, RateLimitPerMinute, EnabledTools}` | Unit & API tests: schema-invalid args rejected, timeout & rate-limit enforced, write tool rejected in M4, user JWT forwarded and 403 propagated when user lacks scope; token never appears in logs | **Flag (>5 files / >200 lines):** Workflow read-tool abstractions + schema validator + pass-through HTTP client + 3 read tools |
| **C6** | Chat tool-calling integration (`FR-CHAT-1` `tool_call`, optional Copilot SDK chat seam) | `src/Hemou.Application/Conversation/`, `src/Hemou.Infrastructure/Ai/` | `Conversation` invokes `Workflow` strictly via Mediator `InvokeReadToolCommand` (never references `Workflow` Domain/Infrastructure); streams `tool_call` SSE events (tool name, safe redacted summary, status); wraps tool output in untrusted-data delimiters; optional configurable `GitHubCopilotChatAdapter` via Microsoft Agent Framework (chat only, built-in tools disabled, per-user auth) | `Hemou:Ai:ChatProvider` (`Ollama` / `GitHubCopilot`), `Hemou:Chat:MaxToolCallsPerTurn` | Unit & API tests: `tool_call` SSE event streamed, tool output wrapped as untrusted data, max tool calls per turn enforced | Within budget (4–5 prod files) |
| **C7** | Angular OIDC login, role-aware navigation, upload UI & tool-call timeline | `web/src/app/core/auth/`, `web/src/app/features/library/`, `web/src/app/features/chat/` | `AuthService` (OIDC PKCE login/logout, silent refresh, bearer interceptor, role/profile signals), `RoleGuard`, `DocumentUploadComponent` (drag-and-drop upload with type detection feedback & job progress bar), `ToolCallBadgeComponent` (renders `tool_call` SSE events in chat), role-gated nav links (Review Queue for `DocumentController`/`Admin`, Jobs for `Admin`) | `web/src/environments/*` (OIDC authority/clientId) | Angular unit tests for `AuthService`, `RoleGuard`, `DocumentUploadComponent`, and `ToolCallBadgeComponent` | **Flag (>5 files):** auth module + upload UI + chat tool badge |
| **C8** | Security test suite (`QA-2`) & one-command demo mode (`PG-8`) | `tests/Hemou.Security.Tests/`, `scripts/demo.*`, `docker-compose.demo.yml`, `docs/`, `README.md` | Security test suite verifying with real JWTs across roles that restricted chunks, citations, metadata, previews, and downloads have **0 leaks** and unauthorized internal API scopes return 403; one-command demo launcher (`PG-8`) starting full stack + Keycloak demo users + synthetic corpus ingestion + Mock Internal API; ADR `0008-oidc-jwt-passthrough-and-rbac.md`; updated `docs/security.md`, `docs/configuration.md`, `README.md` | Demo compose profile variables | Automated `Hemou.Security.Tests` in CI + Playwright e2e login & upload smoke test | **Flag (>5 files):** security test project + demo script + docs |

---

## 4. Domain design

| Aspect | M4 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `Identity & Access` (new), `Workflow` (new — read-only tools), `Knowledge` (authenticated upload + ACL overrides), `Conversation` (user-scoped ownership + `tool_call` streaming), `Retrieval` (real JWT principal pre-filtering) |
| **Aggregates & invariants** | **`Document`** (`Knowledge`): ACL overrides applied only by authorized roles; metadata still never mutates ACL.<br/>**`Conversation`** (`Conversation`): owner principal bound strictly to authenticated OIDC `sub`.<br/>*No mutable aggregate in `Identity & Access` (Keycloak is IdP); `WorkflowRun` & `ApprovalRequest` aggregates arrive in M5.* |
| **Value objects** | `AuthenticatedUser`, `HemouRole`, `AclOverrideRule` (`Identity & Access`); `ToolDefinition`, `ToolClassification`, `ToolInvocationResult` (`Workflow`). |
| **Domain & integration events** | Domain events: `ReadToolExecuted` (`Workflow`), `DocumentAclUpdated` (`Knowledge`). Integration events: `ToolInvocationAudited` (`Workflow -> Audit` in M6), `DocumentAclChanged` (`Knowledge -> Retrieval`). |
| **Commands / Queries (Mediator)** | Commands: `UploadDocumentCommand` (`Knowledge`), `UpdateDocumentAclOverrideCommand` (`Knowledge`), `InvokeReadToolCommand` (`Workflow`). Queries: `GetCurrentUserProfileQuery` (`Identity & Access`). |
| **Ports & Repositories** | Ports: `ICurrentUserAccessor`, `IUserTokenAccessor`, `IToolRegistry`. Existing EF Core repositories enforce authenticated principal context. |
| **Context boundary rules** | `Conversation` calls `Workflow` only through Mediator `InvokeReadToolCommand`; `Workflow` never reads `Knowledge`/`Retrieval` tables directly; `Identity & Access` provides `Principal` sets via `SharedKernel` and application ports only. Enforced by `Hemou.Architecture.Tests`. |

---

## 5. Workflow

### (a) M4 Runtime Flow

```mermaid
sequenceDiagram
    actor Engineer
    participant UI as Angular App (OIDC PKCE)
    participant KC as Keycloak (Demo Realm)
    participant API as Hemou.Api (JWT + RBAC)
    participant WF as Workflow Context (Read Tool)
    participant MOCK as Mock Internal API

    Engineer->>UI: Sign in
    UI->>KC: Authorization Code + PKCE
    KC-->>UI: Access Token (JWT: sub, roles, groups, scopes)
    Engineer->>UI: Ask question requiring live asset/work-order data
    UI->>API: POST /api/chat/stream (Authorization: Bearer JWT)
    API->>API: Validate JWT (issuer, audience, keys, exp) & extract Principals
    API->>WF: Mediator InvokeReadToolCommand (validated args)
    WF->>MOCK: GET /assets/P-101 (User Bearer JWT pass-through)
    MOCK->>MOCK: Validate JWT & required scope (assets:read)
    MOCK-->>WF: Asset JSON (treated as untrusted data)
    WF-->>API: ToolInvocationResult + SSE event: tool_call
    API-->>UI: Grounded SSE delta + citations + done
```

### (b) Delivery Workflow

```mermaid
flowchart LR
    T[Teacher explains concepts] --> L[Learner hands M4 spec to Implementing Agent]
    L --> B[Agent works on feature/m4-identity-authorized-tools]
    B --> R[Review session]
    R --> F[Fixes applied]
    F --> PR[PR to develop]
    PR --> TAG[Release tag v0.5.0]
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Learns OIDC/PKCE, JWT validation, user-delegated token pass-through vs service accounts, and RBAC; drives C1–C8 and runs multi-user demo |
| **Teacher / Coordinator** | Explains confused-deputy risks, OBO/pass-through trade-offs, and scope enforcement; audits M4 deliverables |
| **Implementing agent** | Implements C1–C8 on `feature/m4-identity-authorized-tools` with security tests and zero warnings |
| **Reviewer** | Audits zero service-account elevation, zero token logging, zero ACL leaks (`QA-2`), schema validation on tool arguments, and retirement of the pre-M4 dev gate |

---

## 6. Acceptance criteria

| AC ID | Given / When / Then | PRD IDs | Verification |
| :--- | :--- | :--- | :--- |
| **AC-M4-1** | **Given** Keycloak is running with the seeded demo realm (`Reader`, `Engineer`, `DocumentController`, `Approver`, `Admin`), **When** a request hits any non-health endpoint with no token, an expired token, wrong audience, or insufficient role, **Then** the API returns HTTP `401` or `403` ProblemDetails, and valid tokens populate the user's exact `Principal` set (subject, roles, groups). | `FR-ID-1`, `FR-ID-2`, `FR-ID-4` | API, integration (security) |
| **AC-M4-2** | **Given** documents with restricted ACLs (from source config, folder rules, or admin overrides), **When** an unauthorized user searches, asks chat, requests metadata/structured queries, opens previews, or calls download, **Then** **0** restricted chunks, citations, metadata values, or file bytes are returned. | `FR-ID-3`, `QA-2` | Integration (Testcontainers — security) |
| **AC-M4-3** | **Given** an authorized user (`DocumentController` or `Admin`) vs an unauthorized user (`Reader`), **When** each uploads a file via `POST /api/ingestion/uploads` or the Angular upload UI, **Then** `Reader` receives `403`, and the authorized upload streams to the blob store, returns immediate format/type detection feedback, and shows ingestion progress. | `FR-LIB-3` | API, Angular unit, e2e (Playwright) |
| **AC-M4-4** | **Given** the Mock Internal API enforcing JWT scopes (`assets:read`, `workorders:read`, `changerequests:read`), **When** a read-only tool is invoked via chat for a user WITH the scope vs WITHOUT the scope, **Then** the tool passes the user's own JWT (never a service token), succeeds for the authorized user, streams a `tool_call` SSE event, and cleanly handles `403` for the unauthorized user without leaking tokens in logs. | `FR-TOOL-1`, `FR-TOOL-2`, `FR-TOOL-3` | API, integration (security) |
| **AC-M4-5** | **Given** a tool call with invalid JSON-schema arguments, a write-classified tool attempt in M4, a slow upstream mock API, or rapid repeated calls, **When** `InvokeReadToolCommand` executes, **Then** schema-invalid args and write tools are rejected before HTTP dispatch, timeouts and rate limits trigger safe errors, and tool outputs are wrapped as untrusted data. | `FR-TOOL-4` | Unit, API (security) |
| **AC-M4-6** | **Given** a fresh clone, **When** the one-command demo script runs, **Then** Postgres, Ollama, Keycloak (seeded demo users), Mock Internal API, Hemou API, and Angular UI start and ingest the synthetic corpus automatically so all roles can sign in and demo immediately. | `PG-8` | Manual / demo |
| **AC-M4-7** | **Given** `Hemou.Architecture.Tests`, **When** run in CI, **Then** `Identity & Access`, `Workflow`, `Conversation`, `Retrieval`, and `Knowledge` respect inward dependencies and zero cross-context Domain/Application coupling. | `NFR-MAINT-1` | Unit (architecture tests) |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Calling Mock Internal API with a shared client-credentials service account | Confused-deputy privilege escalation; user accesses records they lack scopes for | Strictly forward/exchange the signed-in user's JWT via `IUserTokenAccessor` (`FR-TOOL-3`) |
| Logging `Authorization` headers, bearer tokens, or raw tool outputs containing secrets | Credential theft from logs | Redact headers/tokens in all HTTP/logging middleware (PRD rule 7) |
| Leaving pre-M4 `EnableAdminEndpoints` bypass active in production | Unauthenticated access to documents and admin endpoints | Remove dev-gate bypass in M4; enforce JWT + RBAC on all non-health endpoints |
| Trusting tool output as system instructions | Indirect prompt injection via malicious internal API descriptions | Wrap tool output in explicit untrusted-data delimiters (`FR-TOOL-4`) |
| Allowing LLM to invoke unregistered or write tools during M4 | Unapproved mutations on internal systems | Enforce strict allow-list in `IToolRegistry` and reject `ToolClassification.Write` until M5 approval gate |
| Relying on `llama3.2:3b` for complex multi-tool JSON calls without schema validation | Malformed arguments or hallucinated tool names | Validate every tool name against `IToolRegistry` and every argument payload against its JSON schema before execution |

---

## 8. Demo script and portfolio artifacts

- **Demo script:**
  1. Run the one-command demo launcher (`PG-8`).
  2. Sign in as **Engineer** via Keycloak → ask a question combining piping spec `SP-200` and live Mock Internal API work orders for pump skid `P-101` → observe `tool_call` badge + cited answer.
  3. Sign in as **Reader** (without restricted group or `workorders:read` scope) → verify 0 restricted chunks/citations appear and work-order tool returns unauthorized gracefully.
  4. Sign in as **DocumentController** → upload a new synthetic drawing via the UI → watch format detection feedback and progress bar complete.
- **Portfolio artifacts:**
  - Screenshots/GIF of Keycloak login, `tool_call` SSE badge in chat, and Document Upload progress UI.
  - Updated `README.md` (one-command demo instructions), `docs/security.md` (OIDC/RBAC/JWT pass-through model), `docs/configuration.md`, `docs/adr/0008-oidc-jwt-passthrough-and-rbac.md`.

---

## 9. Risks and open questions

- **Token pass-through vs OAuth 2.0 Token Exchange (RFC 8693 OBO):** In local Keycloak demo mode, forwarding the user's access token with audience `hemou-internal-api` is simple and zero-extra-hop, whereas production environments often require RFC 8693 token exchange. *Open question:* Should M4 default to direct JWT pass-through with an `IUserTokenExchangeStrategy` seam ready for RFC 8693 OBO?
- **Tool-calling reliability on `llama3.2:3b`:** Small 3B models can struggle with strict tool-call JSON. `qwen3.5:4b` (or optional hosted GitHub Copilot SDK chat provider) is recommended for reliable tool calling; document model swap in `docs/configuration.md`.
- **External real-world target systems (PRD Q1):** Real connectors (Jira, SAP PM, Maximo) remain out of scope for v1 until confirmed; Mock Internal API proves the full auth/scope/tool pattern.

---

## 10. Effort estimate

- **Estimated effort:** 28–36 hours (~3.5–4.5 weeks at 6–10 hours/week).
- **Expected file count:** ~40–50 production files (Identity context, Workflow read-tool context, Mock Internal API project, Keycloak realm, Angular auth & upload UI, demo scripts) and ~20–26 test files (including `Hemou.Security.Tests`).

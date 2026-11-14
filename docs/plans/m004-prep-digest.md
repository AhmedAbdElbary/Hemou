# M4 Prep Digest — Identity & Authorized Tools (`v0.5.0`)

**Spec:** `docs/milestones/M004-identity-authorized-tools.md` | **Domain Model:** `docs/domain-model.md`
**Branch:** `feature/m4-identity-authorized-tools` (branched from verified M3 HEAD)
**Primary PRD IDs (11):** `FR-ID-1`..`FR-ID-4`, `FR-TOOL-1`..`FR-TOOL-4`, `FR-LIB-3`, `PG-8`, `QA-2`
**Extensions:** `FR-CHAT-1` (`tool_call`), `FR-CHAT-4` (user-scoped conversations), `FR-ING-2` (upload), `BS-4` / `FR-RET-2` / `FR-DI-8` (retire dev gate, enforce real JWT/RBAC)
**Audit Depth:** **Deep** (security-critical milestone)

---

## 1. Recommended 3-Phase Split (≤4 Opus Turns)

| Phase | Spec Commits | Scope & Core Deliverables | Key Gate Checks |
| :---: | :---: | :--- | :--- |
| **Phase A** | **C1, C2, C3** | Keycloak Docker Compose + `infra/keycloak/hemou-realm.json` (5 roles: `Reader`, `Engineer`, `DocumentController`, `Approver`, `Admin`, demo users, groups, scopes, PKCE `hemou-web` client); `Identity & Access` context (`AuthenticatedUser`, `HemouRole`, `AclOverrideRule`, `ICurrentUserAccessor`, `IUserTokenAccessor` [never logs tokens], JWT bearer validation with issuer/audience/keys/lifetime, strict CORS, header-only auth — no ambient cookies); **remove `EnableAdminEndpoints`/`DevelopmentPrincipals` dev gate** and apply complete endpoint-to-policy matrix (tested outside `Development`); authenticated multipart `UploadDocumentCommand` (`POST /api/ingestion/uploads`, `DocumentController`/`Admin`, size/sniffing guards) | `dotnet build -warnaserror`, `Hemou.Architecture.Tests`, API tests outside Development covering EVERY route/method in endpoint-to-policy matrix (401/403/404), upload role/spoof tests |
| **Phase B** | **C4, C5, C6** | Standalone `src/Hemou.MockInternalApi/` (.NET 10, assets incl. `P-101`, work orders, change requests; independent JWT issuer + explicitly configured `ValidAudiences` — never disable audience validation — + scope checks returning ProblemDetails); `Workflow` context read-only tools (`ToolDefinition`, `ToolInvocationResult` untrusted, `IToolRegistry`, `IUserTokenExchangeStrategy` [demo pass-through with accepted audience OR RFC 8693 OBO when audiences differ], `InvokeReadToolCommand` rejecting Write tools in M4 + JSON schema validation + per-user rate limit + timeout, `MockInternalApiClient` forwarding ONLY user token — never service account, 3 read tools); `Conversation` → `Workflow` strictly via Mediator emitting `tool_call` SSE events + wrapping tool output in untrusted delimiters; optional `GitHubCopilotChatAdapter` seam (chat-only, built-in tools disabled, per-user auth) | Full `dotnet test`, `Hemou.Security.Tests` (`QA-2`: zero cross-user ACL leaks, wrong-audience token 401, missing-scope 403, write tool rejected in M4, zero tokens in logs) |
| **Phase C** | **C7, C8 + assumptions** | Angular OIDC/PKCE sign-in, explicit `Authorization: Bearer` header on `fetch()` SSE streams (NOT `EventSource`, NOT query-string token; expiry/reconnection handling), upload UI with type detection & progress, tool-call trace badges; one-command Demo Mode (`PG-8`: seeds Keycloak realm, synthetic corpus, Mock Internal API); docs, ADR, `docs/assumptions-and-decisions.md` | `ng lint/test/build`, browser-level SSE bearer-header test, Playwright e2e smoke test |

---

## 2. Critical Pitfalls & Non-Negotiables (Opus Risk Checklist)

1. **Audience validation NEVER disabled:** Mock Internal API explicitly configures accepted audiences (pass-through for demo OR RFC 8693 exchange); test both valid forwarding AND rejection of wrong-audience tokens (`401`).
2. **Complete dev-gate removal:** Map EVERY existing route/method to its RBAC policy + ACL/ownership check + expected 401/403/404, tested OUTSIDE `Development`.
3. **Browser stream auth:** Native `fetch()` bypasses Angular `HttpInterceptor`, so explicitly attach `Authorization: Bearer` in `ChatStreamService`; forbid `EventSource` and query-string tokens.
4. **Zero token leakage:** `IUserTokenAccessor` and HTTP logs must NEVER log bearer tokens.
5. **Model RAM budget:** Test `qwen3.5:4b` only if it fits within 4.8 GB Docker RAM; keep `llama3.2:3b` as default fallback.

# ADR 0008: OIDC/PKCE Authentication, RBAC, and User-Token Tool Forwarding

- **Status:** Accepted (Milestone M4, `v0.5.0`)
- **Context:** Milestones M1–M3 used a development-only endpoint gate (`EnableAdminEndpoints` / `DevelopmentPrincipals`). M4 replaces that gate with real OpenID Connect authentication (Keycloak locally), role-based authorization, per-user conversation ownership, and read-only AI tool calls against an internal enterprise API.

## Decision

1. **Header-only JWT Bearer Auth + Angular OIDC/PKCE:**
   - The Angular SPA uses `angular-auth-oidc-client` (MIT) with Authorization Code + PKCE (`S256`).
   - All API calls (`HttpClient` via `authInterceptor` and `fetch()` SSE in `ChatStreamService`) send `Authorization: Bearer <token>` explicitly. `EventSource` and query-string bearer tokens are forbidden.
   - `Hemou.Api` validates issuer, audience (`ValidateAudience = true` always), signing keys, and lifetime with a small clock skew (`30s`).
2. **RBAC + Document ACL Separation:**
   - Five realm roles (`Reader`, `Engineer`, `DocumentController`, `Approver`, `Admin`) are mapped from `realm_access.roles` into union-evaluated ASP.NET Core policies.
   - `Admin` does **not** bypass document-level ACLs on content reads (`404 Not Found`); explicit ACL overrides (`PUT /api/knowledge/documents/{id}/acl`) are persisted (`0008_document_acl_overrides.sql`) and audited.
   - Conversation ownership is bound strictly to `user:{sub}`.
3. **User-Delegated Tool Execution (Zero Service-Account Elevation):**
   - `Workflow` validates tool existence, `Read` classification, JSON schema (pure BCL `System.Text.Json` `JsonSchemaToolArgumentValidator`, zero external schema dependencies), per-user rate limit, and timeout before any HTTP call.
   - `MockInternalApiClient` forwards the signed-in user's token (`PassThrough` default) or exchanges it (`Rfc8693TokenExchangeStrategy`) — never a service-account credential — and `MockInternalApi` independently validates audience and `scope` claims.

## Consequences

- Zero confused-deputy privilege escalation: downstream APIs enforce the calling user's own scopes.
- Zero bearer tokens appear in logs or query strings.
- Write tools and multi-step approval workflows can layer onto `Workflow` cleanly in M5.

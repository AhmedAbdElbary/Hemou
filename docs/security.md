# Security Model (M4)

1. **OIDC / JWT Authentication & Strict RBAC (`Identity & Access`):**
   - The pre-M4 `EnableAdminEndpoints` / `DevelopmentPrincipals` gate is retired. Every non-health endpoint requires a valid JWT Bearer token (`Authorization: Bearer <token>`).
   - `Hemou.Api` validates issuer (`Authority` / `ValidIssuers`), audience (`ValidateAudience = true` always), signing keys, and lifetime with `30s` clock skew. Startup fails fast (`AuthOptionsValidator`) if neither `Authority` nor `ValidIssuers` is configured.
   - Five realm roles (`Reader`, `Engineer`, `DocumentController`, `Approver`, `Admin`) are mapped from Keycloak `realm_access.roles` into union-evaluated ASP.NET Core policies (`RequireReader`, `RequireEngineer`, `RequireDocumentController`, `RequireApprover`, `RequireAdmin`).
   - `Admin` does **not** bypass document-level ACLs on content reads (`404 Not Found` until explicitly granted via audited `PUT /api/knowledge/documents/{id}/acl`, persisted in `0008_document_acl_overrides.sql`).

2. **Endpoint-to-Policy Matrix:**
   - `GET /api/health`, `GET /api/health/ai`: Anonymous (`503` on unhealthy dependency, zero secrets exposed).
   - `GET /api/me`: Authenticated (any role).
   - `GET /api/knowledge/documents`, `/{id}`, `/{id}/preview`, `/{id}/download`: `RequireReader` + Document ACL pre-filter (`404` on denial).
   - `GET /api/knowledge/documents/{id}/chunks`, `POST /api/knowledge/documents/reprocess`, `PUT /api/knowledge/documents/{id}/acl`: `RequireAdmin` (`403` non-Admin; `/chunks` returns `404` if Admin lacks Document ACL).
   - `GET /api/review/items`, `POST /api/review/items/{id}/decision`, `POST /api/ingestion/uploads`: `RequireDocumentController` (`DocumentController` or `Admin`).
   - `POST /api/ingestion/jobs`, `GET /api/ingestion/jobs`: `RequireAdmin`.
   - `GET /api/ingestion/jobs/{id}`: `RequireReader` + Admin OR job `created_by == sub` (`403` otherwise).
   - `POST /api/chat/stream`, `GET/PATCH/DELETE /api/chat/conversations*`: `RequireReader` + strict `owner_principal == user:{sub}` + Document/chunk ACL verification (`404` on mismatch).

3. **User-Delegated Tool Execution & Untrusted-Data Delimiters (`Workflow`):**
   - `Workflow` validates tool name, `Read` classification (all `Write` tools rejected in M4), JSON schema (pure BCL `System.Text.Json` `JsonSchemaToolArgumentValidator`, failing closed on unknown keywords at startup), per-user rate limit keyed by `sub`, and timeout before any HTTP call.
   - `MockInternalApiClient` sends the signed-in user's token (`PassThrough` default) or exchanges it (`Rfc8693TokenExchangeStrategy`) — never a service-account credential. `Hemou.MockInternalApi` independently validates audience and space-delimited `scope` claims (`assets:read`, `workorders:read`, `changerequests:read`).
   - Retrieved chunks and tool outputs are wrapped in per-call random nonce `<untrusted_source nonce="...">` delimiters with `<` and nonce occurrences escaped (`RagPromptBuilder.EscapeDelimiters`).

4. **Browser Auth, CORS & Zero-Token Logging:**
   - Angular uses `angular-auth-oidc-client` (PKCE `S256`). `authInterceptor` attaches `Authorization: Bearer` only to API URLs, and `ChatStreamService` uses `fetch()` with explicit `Authorization: Bearer` (`EventSource` and query-string tokens are forbidden).
   - Strict CORS: explicit allowed origins, explicit headers (`Authorization`, `Content-Type`, `Accept`), explicit methods, no `AllowCredentials()`.
   - Bearer tokens and `Authorization` headers are never logged (`Hemou.Security.Tests` asserts zero token occurrences in Debug-level logs).

5. **Safe File Handling & Download Hardening:**
   - `POST /api/ingestion/uploads` enforces `RequestSizeLimit` / `MultipartBodyLengthLimit` and `MaxUploadBytes` (`413`), magic-byte sniffing (`MagicByteContentSniffer`, `415` on spoofed extension or denied/unsupported format), and SHA-256 content-addressed storage.
   - Downloads stream with `Content-Disposition: attachment` (sanitized filename, RFC 5987), stored `Content-Type`, and `X-Content-Type-Options: nosniff`.

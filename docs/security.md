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

6. **M5 Workflow Approval Gate, Separation of Duties & SSE Authorization (`QA-2`):**
   - `Write`-classified tools (`create_change_request`, `update_work_order`) never execute inline during chat; `StartWorkflowCommand` persists a `WaitingForApproval` `WorkflowRun` and `Pending` `ApprovalRequest` bound to a canonical `PayloadHash` (`PayloadHasher`) and `IdempotencyKey`.
   - `IWriteToolExecutor` rejects any `ApprovalRequest` not in `DispatchPending`.
   - `DecideApprovalCommand` and `ReauthorizeApprovalCommand` enforce `Approver` role, required tool write scope (`changerequests:write` / `workorders:write`, mapped only to `Approver` and `Admin` in `hemou-realm.json`), `IDocumentAclChecker` on every `involved_document_id`, `MinRemainingTokenLifetimeSeconds`, and Separation of Duties (`403` when `EnforceSeparationOfDuties=true` and `approver == requester`).
   - `EditAndApprove` forbids target-resource retargeting (`400 workflow.target_change_forbidden`), re-validates JSON schema, and transitions to `ReconfirmationRequired` requiring an explicit `Confirm` call.
   - All `Approve`, `EditAndApprove`, `Confirm`, `Reject`, and `Reauthorize` requests bind to `ExpectedRowVersion` and `ExpectedPayloadHash` (`409 workflow.stale_confirmation` with refreshed `ApprovalDetailDto` on mismatch).
   - `DispatchAttemptedAtUtc` prohibits first dispatch after `ExpiresAtUtc` while permitting idempotent outcome reconciliation for already-dispatched requests.
   - Resolved/exchanged dispatch tokens are re-validated (scopes, `exp` claim, `MinRemainingTokenLifetimeSeconds`) immediately before HTTP dispatch, failing closed to `AwaitingReauthorization`.

7. **M6 Tamper-Evident Audit, PII Redaction, and Telemetry Scrubbing (`FR-AUD-1`–`FR-AUD-3`, `NFR-PRIV-1`, `NFR-OBS-1`):**
   - `audit.audit_entries` is protected by `BEFORE UPDATE OR DELETE` and `BEFORE TRUNCATE` triggers; `sequence_number` is allocated contiguously (`head + 1`) under `pg_advisory_xact_lock`.
   - `/api/audit`, `/api/audit/export`, `/api/audit/verify`, and `/api/eval/runs*` require `RequireAdmin` (`403` for all other roles). CSV exports neutralize formula injection (`= + - @ \t \r`).
   - `RegexAndFieldPiiRedactor` redacts M2 `IsPersonalData` fields (`drawn_by`, `checked_by`, `approved_by`, `inspector_name`) and configured `Hemou:Audit:PiiPatterns`.
   - `CaptureGenAiContent` defaults to `false`, and `SensitiveDataScrubbingProcessor` redacts `Authorization`, cookies, and JWT-looking values from exported OTel spans.
   - `GET /api/approvals` returns `200 OK` with an ACL-filtered list; `GET /api/approvals/{id}` and `GET /api/workflows/{id}` return `404` for unauthorized callers (preventing existence leaks).
   - `GET /api/approvals/stream` requires `Authorization: Bearer` header (rejecting `access_token` query parameters with `401`), terminates at the caller's JWT `exp`, and re-evaluates caller ownership or (`Approver` ∧ tool write scope ∧ document ACL) **per event** on both live delivery and `Last-Event-ID` replay.
   - Zero bearer or refresh tokens are persisted in `workflow.*` tables (`SerializedAgentState` enforces a recursive JSON property-name denylist and JWT regex).
   - `Hemou.MockInternalApi` enforces `If-Match` (`428` missing, `412` stale) and commits mutations + `(idempotency_key, operation, payload_hash)` in a single SQLite transaction (`422` on conflicting payload reuse).

8. **M10 Service Graph Per-Hop ACL (`AC-M10-3`):**
   - `GET /api/graph/limits`, `GET /api/graph/nodes`, `GET /api/graph/nodes/{id}/impact`, and `GET /api/graph/edges/{id}/evidence` require `RequireReader`. Unknown or invisible nodes and edges return `404` (no existence leak).
   - Every traversal hop requires the edge's `allowed_principals` to overlap the caller's principals, the owning repository's live ACL to admit the caller, and an authorized assertion on the target node. An unauthorized intermediate stops the walk, so hidden services are never reachable, counted, or reflected in truncation flags.
   - Traversal is bounded by depth, node, edge, and `statement_timeout` caps (`Hemou:CodeKnowledge:Graph`). Edge evidence is read only from the edge's own commit snapshot with the caller's principals; a missing snapshot returns `stale = true` without text.
   - GraphRAG reads the graph only through `IServiceGraphReadService` (architecture-tested), so chat answers inherit the same per-hop ACL.
   - Graph-edge citations are re-verified on history reload and follow-up turns: `CompositeCitationAclVerifier` calls `FilterAuthorizedEdgeIdsAsync`, which uses the same ACL as edge evidence. A revoked edge or repository redacts the answer.
   - Repository-controlled graph names (seed and services) never enter the system prompt. They appear only inside `RagPromptBuilder`'s nonce-delimited untrusted evidence blocks.

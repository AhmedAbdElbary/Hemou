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

---

## 8. M7 STRIDE Threat Model (`NFR-SEC-1`, `NFR-SEC-2`)

| Threat Category | Target / Asset | Threat Scenario | Mitigation & Control |
| :--- | :--- | :--- | :--- |
| **Spoofing** | `Hemou.Api`, `Hemou.MockInternalApi`, Admin UI | Forged JWT, expired token, or missing audience/issuer | OIDC/JWT validation with `ValidateAudience = true`, `ValidIssuers`/`Authority` fail-fast `AuthOptionsValidator`, `30s` clock skew, PKCE `S256` in Angular (`roleGuard`). |
| **Tampering** | Uploaded files, ZIP/Office XML, Audit log, Metadata | Zip bomb, `../../` path traversal, compressed Office XML bomb, metadata ACL spoofing (`allowed_principals`), audit log deletion | `Hemou.ParseWorker` out-of-process isolation + byte-counting streams (`MaxUncompressedBytes`, `MaxExpandedOfficeBytes`, `MaxDepth`, `MaxEntryCount`), canonical path validation, `Document.ForbiddenMetadataKeys` rejection, append-only `audit.audit_entries` triggers + hash chain. |
| **Repudiation** | Admin configuration changes, approvals, tool calls | Admin denies changing format/provider/ACL or user denies write action | Transactional outbox `AdminChangeAuditedV1` (`OutboxUnitOfWorkDecorator`) in the same DB transaction; hash-chained `audit.audit_entries` with contiguous `sequence_number`. |
| **Information Disclosure** | AI provider API keys, document ACLs, telemetry, caches | `/api/admin/ai-providers` leaks `apiKey`; child ZIP/email attachments leak parent-restricted docs; retrieval cache serves revoked doc; OTel logs JWTs | Zero-secret Admin DTOs (`hasSecret` + `secretRef` only, raw keys rejected); child `Document`s inherit parent `AccessControlList`; ACL-aware retrieval cache invalidated on ACL revocation; `SensitiveDataScrubbingProcessor` + `CaptureGenAiContent=false`. |
| **Denial of Service** | `Hemou.Api`, `Hemou.ParseWorker`, Ollama, OCR worker | Chat/upload floods, malicious PDF/Office/ZIP exhausting RAM/CPU, OCR CPU starvation | Per-user & per-IP ASP.NET Core rate limiting (`429` + `Retry-After`) with stricter buckets on `/api/chat/stream` and `/api/ingestion/uploads`; isolated `ParseWorker` memory/CPU/timeout limits; optional OCR worker concurrency `1` + per-page/doc/pixel limits; Polly circuit breakers & `DeadLettered` poison jobs. |
| **Elevation of Privilege** | Chat LLM / RAG tools, Admin endpoints, `Write` tools | Direct/indirect prompt injection tricks LLM into calling tools or leaking system prompt; non-Admin calls `/api/admin/*` | `IPromptGuardrail` (`InputOutputPromptGuardrail`), nonce-tagged `<untrusted_source nonce="...">` delimiters, `RequireAdmin` (`403` non-Admin), `Approver` Separation of Duties + `ReconfirmationRequired` on `EditAndApprove`. |

---

## 9. Pinned OWASP ASVS 4.0.3 Level 2 Applicability Matrix (`NFR-SEC-1`)

| ASVS 4.0.3 Control | Requirement Summary | Applicable (Y/N & Reason) | Implementation Evidence (M0–M7) | Verification / Test Name |
| :--- | :--- | :--- | :--- | :--- |
| **V1.2.2** | Communications between components are authenticated | **Y** — API, MockInternalApi, and OIDC broker communicate over authenticated channels | JWT Bearer passthrough / RFC 8693 token exchange (`Rfc8693TokenExchangeStrategy`) | `Hemou.Security.Tests` (M4 JWT/scope suite) |
| **V2.1.1 / V2.2.1** | Anti-automation / rate limiting on sensitive endpoints | **Y** — Chat streaming and file uploads are resource-intensive | ASP.NET Core per-user & per-IP rate limiter (`Hemou:Security:RateLimit`) returning `429` + `Retry-After` | `SecurityHeadersAndRateLimitTests` |
| **V3.5.2 / V3.5.3** | Stateless session tokens (JWT) verified for signature, issuer, audience, expiry | **Y** — Core API & MockInternalApi auth | `AddJwtBearer` with `ValidateAudience=true`, `AuthOptionsValidator`, `30s` skew; `access_token` query param rejected | `AuthSecurityTests` (M4) + `M5ApprovalSecurityTests` |
| **V4.1.1 / V4.1.3** | Principle of least privilege & deny-by-default RBAC | **Y** — 5-role RBAC + document ACLs | `RequireAdmin` (`403` non-Admin), `RequireDocumentController`, `IDocumentAclChecker` (`404` on denial), `Admin` does not bypass doc ACL | `AdminEndpointsTests` (403 role matrix) + `us6-admin-reprocess.spec.ts` |
| **V4.2.1 / V4.2.2** | Anti-CSRF & Separation of Duties on sensitive state changes | **Y** — Stateless Bearer auth + human approval gates | Bearer-only auth (no cookie auth, no `AllowCredentials()`); `EnforceSeparationOfDuties=true` (`403` self-approval) | `M5ApprovalSecurityTests` |
| **V5.1.1 / V5.2.1** | Input validation & sanitization against injection | **Y** — Structured queries, metadata schemas, prompt inputs | `JsonSchemaToolArgumentValidator`, parameterized SQL (`StructuredMetadataQuery`), `Document.ForbiddenMetadataKeys`, `IPromptGuardrail` | `PromptInjectionRedTeamTests` (16 cases) + `FormatsAndTypesAdminComponent` spec |
| **V5.3.3 / V5.3.6** | Output encoding & XSS / CSV formula-injection prevention | **Y** — Angular Markdown rendering & CSV audit export | `DOMPurify` (`markdown-sanitizer.ts`), strict CSP header, CSV formula neutralization (`= + - @ \t \r`) | `m3-chat-security-a11y.spec.ts` + `M6AuditSecurityTests` |
| **V6.4.1** | Secret management: secrets never exposed in APIs, logs, or source | **Y** — AI provider keys & OIDC tokens | `AdminAiProviderDto` exposes `secretRef` + `hasSecret` only; `SensitiveDataScrubbingProcessor`; `gitleaks` CI gate | `AdminEndpointsTests` (sentinel secret never returned) + `ProfilesAndProvidersAdminComponent` spec |
| **V7.1.1 / V7.2.1** | Security logging & tamper-evident audit trail | **Y** — Enterprise audit requirement | `audit.audit_entries` append-only triggers, SHA-256 hash chain, `AdminChangeAuditedV1` outbox, PII redaction | `M6AuditChainTests` + `AdminOutboxTransactionTests` + `AdminEndpointsTests` (US-6 outbox row) |
| **V8.2.1 / V8.3.4** | Sensitive data in caches & telemetry | **Y** — Retrieval cache & OTel spans | ACL-scoped retrieval cache invalidated on ACL revocation; `CaptureGenAiContent=false` | `ResilienceAndCachingTests` (ACL revocation, reprocess, commit/invalidate race) |
| **V9.1.1** | TLS / HSTS for transport security | **Y** — Production deployments | `Hemou:Security:EnableHsts` + `RequireHttpsMetadata=true` default | `SecurityHeadersAndRateLimitTests` |
| **V10.3.2** | Integrity of third-party / ML model artifacts | **Y** — Local ONNX reranker & NuGet/npm deps | SHA-256 verification on ONNX model startup; `docs/plans/m007-license-scan.md` + `NU1901`–`NU1904` audit | `RerankerIntegrityTests` (M3) + CI `dotnet restore` |
| **V12.1.1 / V12.3.1 / V12.4.1** | Safe file upload, path-traversal, and archive/parser isolation | **Y** — Multi-format ingestion & ZIP archives | `MagicByteContentSniffer`, `MaxUploadBytes` (`413`), `Hemou.ParseWorker` isolation, `ZipArchiveHandler` (ratio/bytes/depth/traversal), `X-Content-Type-Options: nosniff` | `ZipBombAndTraversalTests` + `ParseWorkerIsolationTests` (M7 Phase A) |
| **V14.4.1–V14.4.7** | HTTP security response headers (CSP, `nosniff`, `X-Frame-Options`, `Referrer-Policy`) | **Y** — All `Hemou.Api` HTTP responses | Security headers middleware (`Hemou:Security:CspPolicy`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, `Permissions-Policy`) | `SecurityHeadersAndRateLimitTests` |
| **V11 / V13.4** | Dedicated cryptographic hardware / GraphQL | **N/A** — Hemou uses standard OIDC/TLS and REST/SSE Minimal APIs without GraphQL | — | — |


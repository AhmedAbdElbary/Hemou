window.HEMOU_COURSE = window.HEMOU_COURSE || {};

window.HEMOU_COURSE.modulesPart2 = [
  {
    id: "m05",
    code: "M-05",
    milestone: "M4",
    release: "v0.5.0",
    title: "OIDC Identity, RBAC, Authorized Tools & MockInternalApi (M4)",
    subtitle: "Keycloak 26.1.4 PKCE S256, header-only fetch() SSE, 5-role union & 401->403->404 matrix, PassThrough vs RFC 8693 token forwarding, MockInternalApi surface, pure-BCL schema validator & M4 audit remediations",
    objectives: [
      "Trace Keycloak 26.1.4 OIDC Authorization Code + PKCE S256 (hemou-realm.json, fullScopeAllowed=false, scopeMappings) and header-only Bearer auth on Angular HttpClient and fetch() SSE.",
      "Apply the 5-role union RBAC policy and 401 -> 403 -> 404 matrix, including why Admin does NOT bypass document ACLs without an explicit audited override.",
      "Contrast user-delegated tool execution (PassThroughTokenExchangeStrategy vs Rfc8693TokenExchangeStrategy) against confused-deputy service accounts across the full Hemou.MockInternalApi surface.",
      "Explain pure-BCL System.Text.Json schema validation, post-tool prompt re-budgeting (1024 tokens), and M4 Audit Remediations (Items 1, 2, 4, 8)."
    ],
    diagramIds: ["svg-05-oidc-tools"],
    screenshots: [],
    decisionIds: ["ADR-0008", "X-03", "X-05", "X-08", "M4-R1", "M4-R2", "M4-R4", "M4-R8"],
    sections: [
      {
        heading: "1. Retiring the Dev Gate: Keycloak 26.1.4 OIDC/PKCE S256 & Header-Only Fetch SSE",
        bodyHtml: `
<p>Milestones M1–M3 ran behind a development-only bypass (<code>EnableAdminEndpoints</code> / <code>DevelopmentPrincipals</code>). M4 (<code>ADR-0008</code>) permanently retires that gate and enforces real OpenID Connect / JWT authentication on every non-health route:</p>
<ul>
  <li><strong>Keycloak <code>26.1.4</code> Realm (<code>infra/keycloak/hemou-realm.json</code>, <code>LA-12</code>):</strong> defines the <code>hemou-web</code> public PKCE client (<code>pkce.code.challenge.method: S256</code>, <code>directAccessGrantsEnabled: false</code>, <code>fullScopeAllowed: false</code>) alongside explicit built-in scopes (<code>basic</code> for <code>sub</code>, <code>roles</code> for <code>realm_access.roles</code>, <code>profile</code>, <code>email</code>, <code>groups</code>, and <code>hemou-api-audience</code>). In Keycloak 26, declaring custom <code>clientScopes</code> suppresses implicit default scopes unless listed explicitly.</li>
  <li><strong>Fail-Fast JWT Validation (<code>AuthOptionsValidator</code>):</strong> <code>Hemou.Api</code> configures <code>AddJwtBearer</code> with <code>MapInboundClaims = false</code>, <code>ValidateIssuer = true</code>, <code>ValidateAudience = true</code> (never disabled), <code>ValidateLifetime = true</code>, and <code>30s</code> clock skew. Startup fails fast if neither <code>Authority</code> nor <code>ValidIssuers</code> is configured.</li>
  <li><strong>Header-Only Bearer Auth on Angular <code>fetch()</code> SSE (<code>C-1</code>):</strong> <code>angular-auth-oidc-client</code> (<code>22.0.3</code>, MIT) drives PKCE login. While <code>auth.interceptor.ts</code> attaches <code>Authorization: Bearer &lt;token&gt;</code> to <code>HttpClient</code> requests, native browser <code>fetch()</code> bypasses Angular's <code>HttpInterceptor</code>. Therefore <code>ChatStreamService</code> calls <code>AuthService.getValidAccessToken()</code> and attaches the header explicitly—<code>EventSource</code> and query-string tokens are strictly forbidden. On <code>401</code>, it attempts one token refresh and reconnects or prompts re-login.</li>
  <li><strong>Strict CORS &amp; Zero-Token Logging:</strong> CORS restricts explicit origins, headers (<code>Authorization</code>, <code>Content-Type</code>, <code>Accept</code>), and methods with no <code>AllowCredentials()</code> (eliminating ambient-cookie CSRF). <code>Hemou.Security.Tests</code> asserts zero bearer tokens appear in Debug-level logs.</li>
</ul>
        `,
        codeRefs: [
          "infra/keycloak/hemou-realm.json",
          "src/Hemou.Infrastructure/Identity/AuthOptionsValidator.cs",
          "web/src/app/core/auth/auth.service.ts",
          "web/src/app/core/auth/auth.interceptor.ts"
        ]
      },
      {
        heading: "2. Five Realm Roles, Union Evaluation & the 401 -> 403 -> 404 Matrix",
        bodyHtml: `
<p><code>KeycloakJwtClaimsHelper</code> and <code>HttpContextCurrentUserAccessor</code> map <code>sub</code> to <code>user:{sub}</code> (always placed at <code>AllPrincipals[0]</code> so conversation ownership binds strictly to OIDC <code>sub</code>), <code>groups</code> to <code>group:{name}</code>, and <code>realm_access.roles</code> to the five realm roles: <code>Reader</code>, <code>Engineer</code>, <code>DocumentController</code>, <code>Approver</code>, and <code>Admin</code>. Multi-role callers receive the <strong>union</strong> of their roles.</p>
<table>
  <thead>
    <tr><th>Route &amp; Method (Real Routes, <code>LA-1</code>)</th><th>Policy</th><th>Content ACL / Ownership Check</th><th>Denial</th></tr>
  </thead>
  <tbody>
    <tr><td><code>GET /api/health</code>, <code>/api/health/ai</code></td><td>Anonymous</td><td>None (zero secrets/URLs exposed)</td><td><code>503</code> if unhealthy</td></tr>
    <tr><td><code>GET /api/me</code></td><td>Authenticated</td><td>Caller JWT claims only</td><td><code>401</code></td></tr>
    <tr><td><code>GET /api/knowledge/documents</code>, <code>/{id}</code>, <code>/{id}/preview</code>, <code>/{id}/download</code></td><td><code>RequireReader</code></td><td>SQL Document ACL pre-filter (Admin does <strong>not</strong> bypass)</td><td><code>401</code> &rarr; <code>404</code></td></tr>
    <tr><td><code>GET /api/knowledge/documents/{id}/chunks</code> (<code>M4-R4</code>)</td><td><code>RequireAdmin</code></td><td>Document ACL check (explicit override required)</td><td><code>401</code> &rarr; <code>403</code> &rarr; <code>404</code></td></tr>
    <tr><td><code>PUT /api/knowledge/documents/{id}/acl</code>, <code>POST .../reprocess</code></td><td><code>RequireAdmin</code></td><td>Persisted in <code>0008_document_acl_overrides.sql</code></td><td><code>401</code> &rarr; <code>403</code></td></tr>
    <tr><td><code>GET /api/review/items</code>, <code>POST .../decision</code>, <code>POST /api/ingestion/uploads</code></td><td><code>RequireDocumentController</code></td><td>Review checks doc ACL; uploads seed uploader <code>user:{sub}</code> &cup; policy</td><td><code>401</code> &rarr; <code>403</code> &rarr; <code>404</code></td></tr>
    <tr><td><code>POST /api/ingestion/jobs</code>, <code>GET /api/ingestion/jobs</code> (<code>LA-3</code>)</td><td><code>RequireAdmin</code></td><td>Admin-only job control &amp; listing</td><td><code>401</code> &rarr; <code>403</code></td></tr>
    <tr><td><code>GET /api/ingestion/jobs/{id}</code></td><td><code>RequireReader</code></td><td>Admin OR job <code>created_by == sub</code> (<code>0007</code>)</td><td><code>401</code> &rarr; <code>403</code></td></tr>
    <tr><td><code>POST /api/chat/stream</code>, <code>/api/chat/conversations*</code></td><td><code>RequireReader</code></td><td><code>owner_principal == user:{sub}</code> + chunk ACL</td><td><code>401</code> &rarr; <code>404</code></td></tr>
  </tbody>
</table>
<blockquote><strong>Critical ACL Invariant (<code>LA-10</code>, <code>X-03</code>):</strong> <code>Admin</code> holds operational authority (jobs, reprocessing, ACL overrides) but <strong>never</strong> bypasses document ACLs on content reads. An Admin without an ACL entry receives <code>404 Not Found</code> until an audited <code>PUT /api/knowledge/documents/{id}/acl</code> override is recorded in <code>knowledge.documents</code> (<code>acl_overridden</code>, <code>acl_overridden_by</code>, <code>acl_overridden_at</code>) so overrides survive FullSync and Reprocess. Note <code>LA-1</code>/<code>LA-2</code>: real routes remain <code>/api/review/items</code> and bulk <code>.../reprocess</code>, and revision history is served inside <code>GET /api/knowledge/documents/{id}</code>.</blockquote>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Identity/HemouAuthorizationPolicies.cs",
          "src/Hemou.Infrastructure/Identity/HttpContextCurrentUserAccessor.cs",
          "src/Hemou.Infrastructure/Persistence/Migrations/0007_upload_jobs_and_creator.sql",
          "src/Hemou.Infrastructure/Persistence/Migrations/0008_document_acl_overrides.sql",
          "src/Hemou.Api/Endpoints/KnowledgeEndpoints.cs"
        ]
      },
      {
        heading: "3. User-Delegated Tool Execution & Full Hemou.MockInternalApi Surface",
        bodyHtml: `
<p>Calling an internal enterprise API with a shared client-credentials service account creates a <strong>confused-deputy</strong> vulnerability: a low-privilege <code>Reader</code> could trick the LLM into reading or mutating records they lack permission to touch. Hemou enforces strict user delegation via <code>IUserTokenAccessor</code> (in <code>Hemou.Application.Identity.Contracts</code>, keeping <code>Workflow</code> isolated from <code>Identity</code> Domain/Infrastructure) and <code>IUserTokenExchangeStrategy</code>:</p>
<ul>
  <li><strong><code>PassThroughTokenExchangeStrategy</code> (Default, <code>LA-6</code>):</strong> forwards the signed-in user's bearer JWT unchanged when <code>Hemou.MockInternalApi</code> explicitly lists <code>hemou-api</code> in <code>ValidAudiences</code>.</li>
  <li><strong><code>Rfc8693TokenExchangeStrategy</code>:</strong> swaps the caller's token via Keycloak <code>grant_type=urn:ietf:params:oauth:grant-type:token-exchange</code> for a dedicated downstream audience (<code>hemou-internal-api</code>). Audience validation (<code>ValidateAudience = true</code>) is <strong>never</strong> disabled in either mode; tokens meant for the wrong API fail with <code>401</code>.</li>
  <li><strong><code>Hemou.MockInternalApi</code> Full Surface (<code>Program.cs</code>, <code>SqliteEnterpriseStore.cs</code>, <code>MockInternalApiScopes.cs</code>):</strong> independently validates issuer, <code>ValidAudiences</code>, lifetime, and space-delimited <code>scope</code>/<code>scp</code> claims:
    <table>
      <thead>
        <tr><th>Endpoint</th><th>Required Scope</th><th>Preconditions, ETag &amp; Idempotency Behavior</th></tr>
      </thead>
      <tbody>
        <tr><td><code>GET /health</code></td><td>Anonymous</td><td>Returns service health status.</td></tr>
        <tr><td><code>GET /assets/{tag}</code></td><td><code>assets:read</code></td><td>Returns seeded asset (e.g. <code>P-101</code>) with strong <code>ETag: "v{n}"</code> header.</td></tr>
        <tr><td><code>GET /work-orders</code> &amp; <code>GET /work-orders/{id}</code> (M5)</td><td><code>workorders:read</code></td><td>Lists or fetches single work order with strong <code>ETag: "v{n}"</code> (<code>M5-D2</code>).</td></tr>
        <tr><td><code>GET /change-requests/{id}</code></td><td><code>changerequests:read</code></td><td>Fetches change request record with strong <code>ETag: "v{n}"</code>.</td></tr>
        <tr><td><code>POST /change-requests</code> (M5)</td><td><code>changerequests:write</code></td><td>Requires <code>Idempotency-Key</code> (<code>400</code> if missing). Single SQLite tx creates <code>CR-*</code> (<code>201</code>) + idempotency record; conflicting payload reuse returns <code>422</code>.</td></tr>
        <tr><td><code>PATCH /work-orders/{id}</code> (M5)</td><td><code>workorders:write</code></td><td>Requires <code>If-Match</code> (<code>428</code> if missing, <code>412</code> on stale ETag) + <code>Idempotency-Key</code> (<code>400</code> if missing, <code>422</code> on payload conflict) in one SQLite tx.</td></tr>
      </tbody>
    </table>
  </li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.MockInternalApi/Program.cs",
          "src/Hemou.MockInternalApi/SqliteEnterpriseStore.cs",
          "src/Hemou.MockInternalApi/MockInternalApiScopes.cs",
          "src/Hemou.Infrastructure/Workflow/MockInternalApiClient.cs",
          "src/Hemou.Infrastructure/Workflow/PassThroughTokenExchangeStrategy.cs",
          "src/Hemou.Infrastructure/Workflow/Rfc8693TokenExchangeStrategy.cs"
        ]
      },
      {
        heading: "4. Pure-BCL Schema Validation, Re-Budgeting & M4 Audit Remediations",
        bodyHtml: `
<p>Before any tool HTTP dispatch, <code>InvokeReadToolHandler</code> enforces four deterministic guards: allow-listed lookup in <code>IToolRegistry</code>, <code>ToolClassification.Read</code> check (write tools rejected in M4), per-user sliding-window rate limit keyed by <code>sub</code> (<code>SlidingWindowUserToolRateLimiter</code>, single-instance <code>LA-14</code>), and JSON schema validation. Tool outputs are flagged <code>IsUntrusted = true</code> and wrapped in per-call nonce <code>&lt;untrusted_source nonce="..."&gt;</code> delimiters.</p>
<h4>M4 Audit Remediations (Items 1, 2, 4, 8)</h4>
<ul>
  <li><strong>Item 1 (<code>M4-R1</code> — Pure-BCL Schema Validator):</strong> removed <code>JsonSchema.Net</code> (whose transitives carried commercial <code>OSMFEULA</code> terms) and replaced it with zero-dependency <code>System.Text.Json</code> <code>JsonSchemaToolArgumentValidator</code> + <code>ToolSchemaStartupValidator</code>. It supports an explicit keyword allow-list (<code>type</code>, <code>required</code>, <code>properties</code>, <code>additionalProperties</code>, <code>minLength</code>, <code>maxLength</code>, <code>minimum</code>, <code>maximum</code>, <code>enum</code>, <code>pattern</code> with 250ms regex timeout, <code>items</code>) and fails closed on unknown keywords at startup; invalid LLM arguments emit a <code>failed</code> <code>tool_call</code> SSE event rather than throwing <code>500</code>.</li>
  <li><strong>Item 2 (<code>M4-R2</code> — Role-Gated Keycloak Scopes):</strong> set <code>fullScopeAllowed: false</code> on <code>hemou-web</code> and bound <code>workorders:read</code> / <code>changerequests:read</code> via realm <code>scopeMappings</code> exclusively to <code>Engineer</code>, <code>Approver</code>, and <code>Admin</code> (keeping <code>assets:read</code> for <code>Reader</code>+).</li>
  <li><strong>Item 4 (<code>M4-R4</code> — Document Chunks Hardening):</strong> tightened <code>GET /api/knowledge/documents/{id}/chunks</code> to <code>RequireAdmin</code> plus Document ACL check (<code>403</code> non-Admin, <code>404</code> Admin without ACL).</li>
  <li><strong>Item 8 (<code>M4-R8</code> — Post-Tool Prompt Re-Budgeting):</strong> added <code>Hemou:Chat:MaxToolResultTokens</code> (default <code>1024</code>) and post-tool re-budgeting in <code>StreamChatReplyHandler</code>—truncating tool payloads inside nonce delimiters first, then dropping oldest conversation history, while preserving system instructions and security framing inside the 4096-token budget.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Workflow/JsonSchemaToolArgumentValidator.cs",
          "src/Hemou.Infrastructure/Workflow/ToolSchemaStartupValidator.cs",
          "src/Hemou.Application/Workflow/InvokeReadToolHandler.cs",
          "src/Hemou.Application/Conversation/StreamChatReplyHandler.cs",
          "docs/security.md"
        ]
      }
    ],
    codeTrace: [
      { path: "infra/keycloak/hemou-realm.json", role: "Keycloak 26.1.4 realm with 5 roles, fullScopeAllowed=false, PKCE S256, and role-gated scopeMappings" },
      { path: "src/Hemou.Infrastructure/Identity/HemouAuthorizationPolicies.cs", role: "Union-evaluated RBAC policies RequireReader through RequireAdmin" },
      { path: "src/Hemou.Infrastructure/Identity/HttpContextCurrentUserAccessor.cs", role: "Extracts OIDC sub (user:{sub} first), realm_access.roles, and groups into Principal set" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0008_document_acl_overrides.sql", role: "Persistent audited ACL override columns surviving re-ingestion and FullSync" },
      { path: "src/Hemou.MockInternalApi/Program.cs", role: "Standalone .NET 10 enterprise API validating audience + space-delimited scopes across all read/write routes" },
      { path: "src/Hemou.MockInternalApi/SqliteEnterpriseStore.cs", role: "WAL-mode SQLite store enforcing strong ETags, If-Match 412, and single-tx Idempotency-Key (422 conflicts)" },
      { path: "src/Hemou.Infrastructure/Workflow/PassThroughTokenExchangeStrategy.cs", role: "Default user-token pass-through strategy for MockInternalApi calls" },
      { path: "src/Hemou.Infrastructure/Workflow/Rfc8693TokenExchangeStrategy.cs", role: "RFC 8693 OAuth token-exchange strategy when downstream audience differs" },
      { path: "src/Hemou.Infrastructure/Workflow/JsonSchemaToolArgumentValidator.cs", role: "Zero-dependency System.Text.Json schema validator failing closed on unknown keywords" },
      { path: "src/Hemou.Application/Conversation/StreamChatReplyHandler.cs", role: "Streams tool_call SSE events, enforces untrusted delimiters, and re-budgets post-tool prompts" },
      { path: "tests/Hemou.Security.Tests/ZeroLeakAndToolSecurityTests.cs", role: "Verifies 0 cross-user ACL leaks, wrong-audience 401, missing-scope 403, and zero logged tokens" }
    ],
    quiz: [
      {
        id: "m05-q1",
        question: "Why does Angular's ChatStreamService explicitly fetch AuthService.getValidAccessToken() and set the Authorization header on fetch() instead of relying on auth.interceptor.ts or native EventSource?",
        options: [
          "Angular HttpInterceptor only wraps HttpClient, whereas native fetch() bypasses HttpClient interceptors, and native EventSource cannot send custom headers or POST bodies",
          "Keycloak 26.1.4 only accepts bearer tokens inside URL query parameters for SSE",
          "HttpInterceptor strips Authorization headers whenever Accept is text/event-stream",
          "Browser CORS preflight blocks fetch() from reading Authorization headers"
        ],
        correctIndex: 0,
        explanation: "Per M004 and ADR-0008, Angular HttpInterceptor applies only to HttpClient, not native fetch(). Native EventSource cannot attach custom Authorization headers or POST payloads, and query-string tokens are forbidden to avoid proxy/log leakage.",
        refPath: "docs/adr/0008-oidc-jwt-passthrough-and-rbac.md"
      },
      {
        id: "m05-q2",
        question: "In Hemou's 401 -> 403 -> 404 matrix, what happens when a user holding ONLY the Admin role requests GET /api/knowledge/documents/{id}/chunks for a restricted document without an ACL entry or override?",
        options: [
          "200 OK because Admin bypasses all document-level ACLs",
          "403 Forbidden because Admin cannot access /chunks",
          "404 Not Found because RequireAdmin passes, then the Document ACL check denies access with 404 to prevent existence leaks",
          "401 Unauthorized until RFC 8693 token exchange runs"
        ],
        correctIndex: 2,
        explanation: "Per M4 Audit Remediation Item 4 (M4-R4) and LA-10, /chunks requires RequireAdmin (so non-Admins get 403) PLUS a Document ACL check. Admin does not bypass content ACLs, so an Admin lacking an ACL grant or explicit PUT .../acl override receives 404 Not Found.",
        refPath: "docs/security.md"
      },
      {
        id: "m05-q3",
        question: "What does Hemou.MockInternalApi return on PATCH /work-orders/{id} when (a) If-Match is missing, (b) If-Match carries a stale ETag, and (c) Idempotency-Key is reused with a different request body?",
        options: [
          "400, 409, and 403 respectively",
          "428 Precondition Required, 412 Precondition Failed, and 422 Unprocessable Entity respectively",
          "401 Unauthorized, 404 Not Found, and 409 Conflict respectively",
          "412 Precondition Failed for all three cases"
        ],
        correctIndex: 1,
        explanation: "In src/Hemou.MockInternalApi/Program.cs and SqliteEnterpriseStore.cs, missing If-Match returns 428 Precondition Required, a stale ETag returns 412 Precondition Failed, and reusing an Idempotency-Key with a mismatched operation or canonical payload hash returns 422.",
        refPath: "src/Hemou.MockInternalApi/Program.cs"
      },
      {
        id: "m05-q4",
        question: "Why was JsonSchema.Net replaced by JsonSchemaToolArgumentValidator in M4 Audit Remediation Item 1 (M4-R1)?",
        options: [
          "JsonSchema.Net did not support System.Text.Json",
          "Transitive packages of JsonSchema.Net carried commercial OSMFEULA license terms violating Hemou's permissive-only license policy",
          "JsonSchema.Net bypassed per-user rate limiting in Workflow",
          "JsonSchema.Net required PostgreSQL advisory locks at startup"
        ],
        correctIndex: 1,
        explanation: "Per M4-R1 in docs/assumptions-and-decisions.md, JsonSchema.Net transitives carried OSMFEULA commercial terms. It was replaced by pure-BCL System.Text.Json JsonSchemaToolArgumentValidator + ToolSchemaStartupValidator, which fails closed on unknown schema keywords at startup.",
        refPath: "src/Hemou.Infrastructure/Workflow/JsonSchemaToolArgumentValidator.cs"
      }
    ]
  },

  {
    id: "m06",
    code: "M-06",
    milestone: "M5",
    release: "v0.6.0",
    title: "Agent Framework Workflows & Human Approval Gates (M5)",
    subtitle: "WorkflowRun & ApprovalRequest invariants, Microsoft.Agents.AI.Workflows 1.28.0 RequestPort checkpointing, hard DispatchPending gate, anti-retarget & stale confirmation, atomic TryClaimAsync, startup recovery & JWT-exp SSE",
    objectives: [
      "Model the WorkflowRun and ApprovalRequest aggregates (0009_workflows_and_approvals.sql) including SerializedAgentState's token denylist and the 8 ApprovalStatus states.",
      "Trace Microsoft.Agents.AI.Workflows 1.28.0 (DraftStepExecutor -> RequestPort('approval') -> CompleteStepExecutor) behind IWorkflowRunner across process restarts.",
      "Verify the hard IWriteToolExecutor DispatchPending gate, Separation of Duties, EditAndApprove anti-retarget + ReconfirmationRequired, and ExpectedRowVersion/ExpectedPayloadHash (409 workflow.stale_confirmation).",
      "Analyze crash-safe execution using TryClaimAsync, dispatch_attempted_at expiry boundaries, CancellationToken.None HTTP dispatch, WorkflowStartupRecoveryHostedService, and JWT-exp-bounded /api/approvals/stream SSE."
    ],
    diagramIds: ["svg-06-workflow-approvals"],
    screenshots: [],
    decisionIds: ["ADR-0009", "X-03", "X-08", "X-09", "M5-D1", "M5-D2", "M5-D3", "M5-D4", "M5-D5", "M5-D6"],
    sections: [
      {
        heading: "1. WorkflowRun, ApprovalRequest & SerializedAgentState Token Denylist",
        bodyHtml: `
<p>Milestone M5 activates write-classified enterprise tools (<code>create_change_request</code>, <code>update_work_order</code>) for <strong>US-5</strong> without ever letting an LLM or background worker mutate enterprise state unapproved (<code>ADR-0009</code>):</p>
<ul>
  <li><strong>Persistence Schema (<code>0009_workflows_and_approvals.sql</code>):</strong> creates <code>workflow.workflow_runs</code>, <code>workflow.workflow_steps</code>, and <code>workflow.approval_requests</code> (with unique index <code>uq_approval_requests_idempotency_key</code>, <code>payload_hash</code>, <code>row_version</code>, <code>execution_intent_recorded_at</code>, and <code>dispatch_attempted_at</code>).</li>
  <li><strong><code>SerializedAgentState</code> Security Invariant:</strong> enforces a recursive JSON property-name denylist and JWT regex rejection before saving checkpoints into <code>serialized_agent_state</code> JSONB—ensuring bearer or refresh tokens are <strong>never</strong> persisted in Postgres.</li>
  <li><strong><code>ApprovalRequest</code> State Machine &amp; Hard Gate:</strong> tracks <code>Pending</code>, <code>ReconfirmationRequired</code>, <code>DispatchPending</code>, <code>AwaitingReauthorization</code>, <code>Executed</code>, <code>Rejected</code>, <code>Expired</code>, and <code>Failed</code>, binding an immutable <code>IdempotencyKey</code>, <code>ActionDiff</code> (before/after + <code>TargetVersionETag</code>, mapped via EF <code>ComplexProperty</code> per <code>M5-D5</code>), canonical <code>PayloadHash</code> (<code>PayloadHasher</code>), <code>ExpiresAtUtc</code>, and separate <code>RequesterPrincipal</code>, <code>ApproverPrincipal</code>, and <code>ExecutorPrincipal</code>. <code>IWriteToolExecutor</code> (<code>ApprovalWriteToolExecutor</code>) rejects any execution attempt unless <code>ApprovalRequest.Status == DispatchPending</code>.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Persistence/Migrations/0009_workflows_and_approvals.sql",
          "src/Hemou.Domain/Workflow/WorkflowRun.cs",
          "src/Hemou.Domain/Workflow/ApprovalRequest.cs",
          "src/Hemou.Domain/Workflow/SerializedAgentState.cs",
          "src/Hemou.Infrastructure/Workflow/ApprovalWriteToolExecutor.cs"
        ]
      },
      {
        heading: "2. Microsoft Agent Framework 1.28.0 Checkpointing Behind IWorkflowRunner",
        bodyHtml: `
<p><code>Microsoft.Agents.AI.Workflows</code> (<code>1.28.0</code>, MIT) lives strictly inside <code>Hemou.Infrastructure</code> behind <code>Hemou.Application.Workflow.IWorkflowRunner</code> (<code>M5-A3</code>), keeping <code>Domain</code> and <code>Application</code> completely free of Agent Framework types:</p>
<ol>
  <li><strong>2-Executor + <code>RequestPort</code> Graph (<code>M5-A15</code>):</strong> <code>AgentFrameworkWorkflowRunner</code> wires <code>DraftStepExecutor</code> &rarr; <code>RequestPort("approval")</code> &rarr; <code>CompleteStepExecutor</code>.</li>
  <li><strong>Pause &amp; Checkpoint:</strong> <code>StartDraftAsync</code> runs <code>InProcessExecution.RunStreamingAsync</code> until <code>RequestInfoEvent</code> + <code>SuperStepCompletedEvent</code> fire, then serializes the AF <code>ICheckpointStore&lt;JsonElement&gt;</code> state as raw JSON (preserving <code>$type</code> metadata in Postgres <code>jsonb</code>) inside <code>WorkflowRun.SerializedAgentState</code> and transitions <code>WorkflowRun</code> to <code>WaitingForApproval</code>.</li>
  <li><strong>Resume Across Fresh DI Hosts:</strong> after the write tool succeeds, <code>ResumeAndCompleteAsync</code> loads the checkpoint into a fresh workflow instance via <code>InProcessExecution.ResumeStreamingAsync</code>, delivers the tool result via <code>SendResponseAsync(ExternalResponse)</code>, and runs <code>CompleteStepExecutor</code> to <code>Completed</code>.</li>
</ol>
        `,
        codeRefs: [
          "src/Hemou.Application/Workflow/IWorkflowRunner.cs",
          "src/Hemou.Infrastructure/Workflow/AgentFrameworkWorkflowRunner.cs",
          "src/Hemou.Infrastructure/Workflow/DraftStepExecutor.cs",
          "src/Hemou.Infrastructure/Workflow/CompleteStepExecutor.cs",
          "src/Hemou.Infrastructure/Workflow/InMemoryJsonCheckpointStore.cs"
        ]
      },
      {
        heading: "3. Separation of Duties, Anti-Retargeting, Optimistic Claim & Crash Recovery",
        bodyHtml: `
<p><code>DecideApprovalHandler</code> and <code>ReauthorizeApprovalHandler</code> eliminate race conditions, TOCTOU target drift, and half-completed crashes through strict ordering:</p>
<ul>
  <li><strong>Authorization &amp; Separation of Duties (<code>M5-A7</code>, <code>M5-A10</code>):</strong> caller must hold <code>Approver</code> (or <code>Admin</code>) role, the required write scope (<code>changerequests:write</code> or <code>workorders:write</code>) in their token, <code>IDocumentAclChecker</code> clearance on all <code>InvolvedDocumentIds</code>, and <code>MinRemainingTokenLifetimeSeconds</code> (<code>60s</code> default) on both the incoming token and resolved/exchanged dispatch token. When <code>EnforceSeparationOfDuties = true</code> (default), <code>approver == requester</code> returns <code>403</code>.</li>
  <li><strong><code>EditAndApprove</code> Anti-Retarget &amp; Stale Confirmation (<code>M5-A16</code>):</strong> editing cannot change the target resource ID/asset tag (<code>400 workflow.target_change_forbidden</code>); it re-runs JSON schema validation, recomputes live <code>ActionDiff</code> and canonical <code>PayloadHash</code>, and moves to <code>ReconfirmationRequired</code>, requiring an explicit <code>Confirm</code> call. Every decision and reauthorization carries <code>ExpectedRowVersion</code> + <code>ExpectedPayloadHash</code>—any mismatch returns <code>409 workflow.stale_confirmation</code> with the refreshed <code>ApprovalDetailDto</code>.</li>
  <li><strong>Atomic Claim &amp; <code>dispatch_attempted_at</code> Expiry Boundary (<code>M5-A5</code>, <code>M5-A17</code>):</strong> <code>EfApprovalRequestRepository.TryClaimAsync</code> executes an atomic conditional SQL <code>UPDATE</code> from <code>Pending | ReconfirmationRequired | AwaitingReauthorization</code> &rarr; <code>DispatchPending</code> with <code>row_version</code> check (<code>409</code> on race) <strong>before</strong> HTTP dispatch. <code>dispatch_attempted_at</code> distinguishes never-dispatched <code>AwaitingReauthorization</code> (blocked once <code>ExpiresAtUtc</code> passes) from already-dispatched requests (eligible for post-expiry idempotent outcome reconciliation).</li>
  <li><strong><code>CancellationToken.None</code> Dispatch &amp; Startup Recovery (<code>M5-A4</code>):</strong> HTTP dispatch runs with <code>CancellationToken.None</code> (decoupled from client <code>RequestAborted</code>). Timeouts (<code>workflow.timeout</code>), <code>401</code>, or transport failures pause in <code>AwaitingReauthorization</code> (never <code>Failed</code> for unknown outcomes). On restart, <code>WorkflowStartupRecoveryHostedService</code> never auto-dispatches (zero tokens stored)—it moves stranded <code>DispatchPending</code> approvals to <code>AwaitingReauthorization</code> and completes any stranded <code>WorkflowRun</code> whose approval already reached <code>Executed</code>. Replay with the same <code>Idempotency-Key</code> against <code>SqliteEnterpriseStore</code> is safe across restarts.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Application/Workflow/DecideApprovalHandler.cs",
          "src/Hemou.Application/Workflow/ReauthorizeApprovalHandler.cs",
          "src/Hemou.Infrastructure/Workflow/Persistence/EfApprovalRequestRepository.cs",
          "src/Hemou.Infrastructure/Workflow/WorkflowStartupRecoveryHostedService.cs",
          "src/Hemou.MockInternalApi/SqliteEnterpriseStore.cs"
        ]
      },
      {
        heading: "4. JWT-Exp-Bounded Approval SSE Stream, M5 Deviations & Known Gaps",
        bodyHtml: `
<p>Real-time approval updates use <strong>Server-Sent Events</strong> (<code>GET /api/approvals/stream</code>, not SignalR) with per-event authorization:</p>
<ul>
  <li><strong>Per-Event Auth &amp; JWT <code>exp</code> Termination (<code>M5-A19</code>):</strong> rejects <code>access_token</code> query parameters with <code>401</code>, links a cancellation token to the caller's JWT <code>exp</code>, and re-evaluates caller ownership or (<code>Approver</code> &and; write scope &and; <code>IDocumentAclChecker</code>) on <strong>every</strong> live and <code>Last-Event-ID</code> replayed event from <code>InMemoryApprovalEventBroadcaster</code> (256-event buffer). Unauthorized detail lookups on <code>GET /api/approvals/{id}</code> and <code>GET /api/workflows/{id}</code> return <code>404</code> (<code>X-03</code>).</li>
  <li><strong>M5 Deviations (<code>M5-D1</code>–<code>M5-D6</code>):</strong> pinned <code>Microsoft.Data.Sqlite</code> to <code>10.0.15</code> (fixing NU1903 GHSA-2m69-gcr7-jv3q); added <code>GET /work-orders/{id}</code> for single-record ETag lookup; extended <code>KeycloakRealmJsonTests</code> to resolve <code>optionalClientScopes</code> for write scopes; introduced <code>CallerIdentityDto</code>, <code>IWorkflowToolCatalog</code>, <code>IDocumentAclChecker</code>, and <code>KnowledgeDocumentAclChecker</code> to satisfy <code>BoundedContextIsolationTests</code>; mapped <code>ActionDiff</code> via EF <code>ComplexProperty</code>; and excluded M4's placeholder <code>create_work_order</code> from <code>InMemoryToolRegistry.ListEnabledTools()</code>.</li>
  <li><strong>M5 Known Gaps:</strong> single-instance 256-event SSE replay buffer (<code>M5-A6</code>, distributed backplane deferred to M11), application-layer ACL post-filter pagination on <code>ListApprovalsQuery</code> (<code>M5-A14</code>), no background auto-dispatch after crash (<code>M5-A4</code>, permanent security invariant), single-node SQLite Mock store (<code>M5-A2</code>), and M5 audit notifications awaiting M6's transactional outbox and hash chain.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Api/Endpoints/ApprovalEndpoints.cs",
          "src/Hemou.Infrastructure/Workflow/InMemoryApprovalEventBroadcaster.cs",
          "src/Hemou.Infrastructure/Workflow/Persistence/DapperApprovalReadStore.cs",
          "web/src/app/features/approvals/approval-card/approval-card.component.ts",
          "docs/milestones/M005-workflows-approvals.md"
        ]
      }
    ],
    codeTrace: [
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0009_workflows_and_approvals.sql", role: "Creates workflow_runs, workflow_steps, approval_requests with unique idempotency_key and dispatch_attempted_at" },
      { path: "src/Hemou.Domain/Workflow/ApprovalRequest.cs", role: "Aggregate enforcing SoD, expiry, anti-retarget, stale confirmation, and DispatchPending invariants" },
      { path: "src/Hemou.Domain/Workflow/SerializedAgentState.cs", role: "Checkpoint VO enforcing recursive JSON property-name token denylist and JWT rejection" },
      { path: "src/Hemou.Infrastructure/Workflow/AgentFrameworkWorkflowRunner.cs", role: "Microsoft.Agents.AI.Workflows 1.28.0 2-executor + RequestPort checkpoint/resume runner" },
      { path: "src/Hemou.Infrastructure/Workflow/ApprovalWriteToolExecutor.cs", role: "Hard IWriteToolExecutor gate requiring ApprovalStatus.DispatchPending before HTTP dispatch" },
      { path: "src/Hemou.Application/Workflow/DecideApprovalHandler.cs", role: "Re-validates scopes/ACLs/SoD/ETag drift, atomic TryClaimAsync, and CancellationToken.None dispatch" },
      { path: "src/Hemou.Infrastructure/Workflow/WorkflowStartupRecoveryHostedService.cs", role: "Moves stranded DispatchPending rows to AwaitingReauthorization and finishes stranded Executed runs" },
      { path: "src/Hemou.Api/Endpoints/ApprovalEndpoints.cs", role: "Header-only Bearer /api/approvals/stream SSE bounded to JWT exp with per-event auth checks" },
      { path: "src/Hemou.MockInternalApi/SqliteEnterpriseStore.cs", role: "Single-transaction SQLite mutation + idempotency store with If-Match ETag checks" },
      { path: "tests/Hemou.Security.Tests/WorkflowApprovalSecurityTests.cs", role: "Verifies SoD 403, anti-retarget, zero unapproved writes, and JWT-exp SSE termination" },
      { path: "docs/adr/0009-agent-framework-workflows-and-approval-gates.md", role: "Authoritative M5 architectural record for workflows, approval gates, and crash recovery" }
    ],
    quiz: [
      {
        id: "m06-q1",
        question: "Why does WorkflowStartupRecoveryHostedService transition stranded DispatchPending approvals to AwaitingReauthorization instead of automatically retrying the HTTP call on API startup?",
        options: [
          "Microsoft.Agents.AI.Workflows 1.28.0 forbids background services from calling HttpClient",
          "Zero bearer or refresh tokens are persisted in Postgres checkpoints, so background recovery has no user credentials and requires an Approver to reauthorize and retry with the same IdempotencyKey",
          "SQLite in Hemou.MockInternalApi does not support idempotency keys across API restarts",
          "ApprovalRequest expires immediately whenever the API process restarts"
        ],
        correctIndex: 1,
        explanation: "Per ADR-0009 and M5-A4, SerializedAgentState and approval_requests never persist bearer or refresh tokens. Startup recovery moves DispatchPending rows to AwaitingReauthorization so an Approver can click Reauthorize & Retry with a fresh JWT and the preserved IdempotencyKey.",
        refPath: "src/Hemou.Infrastructure/Workflow/WorkflowStartupRecoveryHostedService.cs"
      },
      {
        id: "m06-q2",
        question: "What happens if an Approver clicks Edit & Approve and modifies the target asset tag or work-order ID, or submits a confirmation using an outdated row version?",
        options: [
          "EditAndApprove silently retargets the approval and executes immediately",
          "Retargeting is rejected with 400 workflow.target_change_forbidden; stale ExpectedRowVersion or ExpectedPayloadHash returns 409 workflow.stale_confirmation with the refreshed ApprovalDetailDto",
          "Both cases return 404 Not Found to avoid existence leaks",
          "The workflow automatically resets to Pending and deletes the IdempotencyKey"
        ],
        correctIndex: 1,
        explanation: "Per M5-A16 and DecideApprovalHandler, EditAndApprove forbids changing the target resource (400 workflow.target_change_forbidden) and moves valid edits to ReconfirmationRequired, while stale ExpectedRowVersion/ExpectedPayloadHash returns 409 workflow.stale_confirmation.",
        refPath: "src/Hemou.Application/Workflow/DecideApprovalHandler.cs"
      },
      {
        id: "m06-q3",
        question: "What is the exact role of the dispatch_attempted_at column on workflow.approval_requests?",
        options: [
          "It stores the encrypted OAuth token used during HTTP dispatch",
          "It distinguishes never-dispatched AwaitingReauthorization requests (blocked once ExpiresAtUtc passes) from already-dispatched requests (still eligible for post-expiry idempotent outcome reconciliation)",
          "It triggers PostgreSQL to drop expired workflow_steps rows automatically",
          "It records the browser SSE Last-Event-ID sequence number"
        ],
        correctIndex: 1,
        explanation: "Per M5-A17, dispatch_attempted_at prevents initiating a first remote mutation after ExpiresAtUtc while allowing an already-dispatched write (e.g., lost HTTP response or crash) to reconcile its idempotent outcome safely.",
        refPath: "docs/assumptions-and-decisions.md"
      },
      {
        id: "m06-q4",
        question: "How does GET /api/approvals/stream prevent unauthorized data leaks or zombie streams?",
        options: [
          "It uses SignalR WebSockets with cookie-based anti-forgery tokens",
          "It requires Authorization: Bearer (rejecting access_token query params with 401), cancels the stream at the caller's JWT exp, and re-checks caller ownership or Approver + write scope + document ACL on every live and replayed event",
          "It caches all approval diffs globally and checks RBAC only once on initial connect",
          "It streams only WorkflowRun IDs and requires Admin role for all subscribers"
        ],
        correctIndex: 1,
        explanation: "Per ADR-0009, M5-A19, and ApprovalEndpoints.cs, /api/approvals/stream enforces header-only Bearer auth, binds a CancellationTokenSource to the JWT exp claim, and re-evaluates authorization per event at both live broadcast and Last-Event-ID replay.",
        refPath: "src/Hemou.Api/Endpoints/ApprovalEndpoints.cs"
      }
    ]
  },

  {
    id: "m07",
    code: "M-07",
    milestone: "M6",
    release: "v0.7.0",
    title: "Transactional Outbox, Hash-Chained Audit, OTel & Evaluation (M6)",
    subtitle: "OutboxUnitOfWorkDecorator & SKIP LOCKED dispatcher, advisory-locked head+1 audit chain & triggers, separated expirable audit_payloads, OTel GenAI v1.36.0 scrubbing, 76-question golden dataset & honest eval-smoke gate",
    objectives: [
      "Trace OutboxUnitOfWorkDecorator, OutboxDispatcherService (FOR UPDATE SKIP LOCKED + lease + DEAD_LETTER), and atomic outbox_consumer_dedupe across crashes on both sides of acknowledgement.",
      "Explain why audit.audit_entries allocates contiguous head+1 sequence numbers under pg_advisory_xact_lock instead of BIGSERIAL, protected by BEFORE UPDATE/DELETE/TRUNCATE triggers and AuditCanonicalSerializer v1.",
      "Distinguish immutable audit.audit_entries from expirable audit.audit_payloads (AuditRetentionWorker, AuditChainVerifier ValidPayloadExpired, and RegexAndFieldPiiRedactor) plus CSV formula neutralization.",
      "Analyze OTel GenAI v1.36.0 instrumentation (CaptureGenAiContent=false + recursive scrubbing) and honest evaluation outcomes (Passed, Failed, Unmeasured, Diagnostic) over the 76-question eval/golden-dataset.json."
    ],
    diagramIds: ["svg-07-outbox-audit-dsr"],
    screenshots: [
      {
        src: "../screenshots/audit.png",
        caption: "Admin-only Audit Viewer (/audit) with action/actor filters, Verify Chain status badge, and PII-redacted CSV/JSON export"
      },
      {
        src: "../screenshots/evaluation.png",
        caption: "Evaluation Dashboard (/evaluation) comparing runs with explicit Passed, Failed, Unmeasured, and Diagnostic indicators"
      }
    ],
    decisionIds: ["ADR-0010", "X-02", "X-07", "X-08"],
    sections: [
      {
        heading: "1. Transactional Outbox, Lease Recovery & Atomic Consumer Dedupe",
        bodyHtml: `
<p>Writing audit rows in-process outside the business transaction risks losing audit records on crash; holding a distributed lock during business writes bottlenecks throughput. M6 solves both with a Postgres transactional outbox (<code>0010_outbox_and_audit.sql</code>, <code>ADR-0010</code>):</p>
<ul>
  <li><strong><code>OutboxUnitOfWorkDecorator</code>:</strong> wraps <code>IUnitOfWork</code> so buffered versioned integration contracts (<code>ChatTurnCompletedV1</code>, <code>RetrievalReferencesLoggedV1</code>, <code>ReadToolInvokedV1</code>, <code>WriteToolExecutedV1</code>, <code>ApprovalDecisionAuditedV1</code>, <code>AdminChangeAuditedV1</code>, <code>MetadataCorrectionAppliedV1</code>) flush into <code>hemou_meta.outbox_messages</code> on the <strong>same <code>NpgsqlTransaction</code> before <code>CommitAsync</code></strong>. Non-transactional handlers such as <code>InvokeReadToolHandler</code> persist directly via <code>PersistImmediateAsync</code>.</li>
  <li><strong><code>OutboxDispatcherService</code>:</strong> claims unprocessed batches via <code>FOR UPDATE SKIP LOCKED</code> with a <code>claim_token</code> / <code>claimed_until</code> lease, delivers at-least-once to registered <code>IOutboxConsumer</code>s, retries transient failures with backoff, and marks poison messages with <code>DEAD_LETTER:</code> when <code>attempt_count</code> reaches <code>MaxRetryAttempts</code>.</li>
  <li><strong>Atomic <code>outbox_consumer_dedupe</code>:</strong> <code>AuditOutboxConsumer</code> inserts <code>(consumer_name, event_id)</code> into <code>hemou_meta.outbox_consumer_dedupe ON CONFLICT DO NOTHING</code> inside the same consumer transaction as the audit append and commits <strong>before</strong> the dispatcher marks <code>processed_at</code>. A crash after consumer commit but before dispatcher ack is cleanly deduplicated on retry.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Persistence/Migrations/0010_outbox_and_audit.sql",
          "src/Hemou.Infrastructure/Outbox/OutboxUnitOfWorkDecorator.cs",
          "src/Hemou.Infrastructure/Outbox/OutboxDispatcherService.cs",
          "src/Hemou.Infrastructure/Audit/AuditOutboxConsumer.cs"
        ]
      },
      {
        heading: "2. Append-Only Hash Chain, head+1 Sequence, Payload Separation & PII Redaction",
        bodyHtml: `
<p>Audit integrity must hold even while payloads expire under privacy retention or GDPR erasure (<code>AuditPayloadTombstoned</code>):</p>
<ul>
  <li><strong><code>head + 1</code> vs. <code>BIGSERIAL</code> (<code>M6-A1</code>):</strong> <code>AuditOutboxConsumer</code> acquires <code>pg_advisory_xact_lock(600001001)</code>, reads the latest <code>sequence_number</code> and <code>entry_hash</code> from <code>audit.audit_entries</code>, and assigns <code>head + 1</code> explicitly. Unlike PostgreSQL <code>BIGSERIAL</code>—which leaves sequence gaps on rolled-back transactions—<code>head + 1</code> guarantees contiguous <code>0..N</code> numbering from the fixed genesis row (<code>sequence_number = 0</code>), making row deletion unambiguously detectable.</li>
  <li><strong>Append-Only Triggers &amp; <code>AuditCanonicalSerializer</code> v1:</strong> <code>BEFORE UPDATE OR DELETE</code> (row-level) and <code>BEFORE TRUNCATE</code> (statement-level) triggers on <code>audit.audit_entries</code> unconditionally raise an exception. <code>AuditCanonicalSerializer</code> computes SHA-256 over length-prefixed UTF-8 fields: <code>chain_version</code>, <code>sequence_number</code>, <code>id</code>, <code>occurred_at</code> (truncated to UTC microseconds matching <code>timestamptz</code>), <code>actor_principal</code>, <code>action_type</code>, <code>correlation_id</code>, <code>resource_id</code>, <code>source_event_id</code> (null encoded as <code>"\\0"</code>), <code>payload_digest</code>, and <code>prev_hash</code>.</li>
  <li><strong>Separated <code>audit.audit_payloads</code> &amp; <code>AuditRetentionWorker</code>:</strong> redacted payloads live in <code>audit.audit_payloads</code> (with <code>expires_at</code>), keeping raw prompts and document bodies out of default audit logs. When <code>AuditRetentionWorker</code> purges expired rows (or DSR deletion tombstones them), it appends <code>RetentionPayloadPurged</code> (or <code>"AuditPayloadTombstoned"</code>) under the advisory lock without mutating <code>audit_entries</code>. <code>AuditChainVerifier</code> returns <code>ValidPayloadExpired</code> (<code>"chain valid; payload expired/unavailable"</code>) while still verifying every surviving payload against its <code>payload_digest</code>.</li>
  <li><strong><code>RegexAndFieldPiiRedactor</code> &amp; CSV Formula Neutralization:</strong> redacts M2 <code>IsPersonalData</code> fields (<code>drawn_by</code>, <code>checked_by</code>, <code>approved_by</code>, <code>inspector_name</code>) and <code>Hemou:Audit:PiiPatterns</code> across entries and exports. <code>ExportAuditEntriesQueryHandler</code> neutralizes spreadsheet formula injection by prefixing cells starting with <code>=</code>, <code>+</code>, <code>-</code>, <code>@</code>, <code>\\t</code>, or <code>\\r</code> with <code>'</code>. All <code>/api/audit*</code> routes require <code>RequireAdmin</code> (<code>M6-A2</code>: <code>Auditor</code> role omitted in v1 to prevent Keycloak drift).</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Domain/Audit/AuditCanonicalSerializer.cs",
          "src/Hemou.Domain/Audit/AuditChainVerifier.cs",
          "src/Hemou.Infrastructure/Audit/AuditRetentionWorker.cs",
          "src/Hemou.Infrastructure/Audit/RegexAndFieldPiiRedactor.cs",
          "src/Hemou.Application/Audit/ExportAuditEntriesQueryHandler.cs",
          "src/Hemou.Api/Endpoints/AuditEndpoints.cs"
        ]
      },
      {
        heading: "3. OpenTelemetry GenAI v1.36.0 & Recursive Span/Log Scrubbing",
        bodyHtml: `
<p><code>ObservabilityServiceRegistration.cs</code> wires OpenTelemetry traces, metrics, and structured logs across ASP.NET Core, <code>Npgsql</code>, <code>HttpClient</code>, and Mediator, exporting over OTLP to OTel Collector / .NET Aspire Dashboard:</p>
<ul>
  <li><strong>Pinned GenAI Semantic Conventions (<code>M6-A3</code>):</strong> <code>IChatClient</code> and <code>IEmbeddingGenerator</code> wrap <code>Microsoft.Extensions.AI</code> <code>11.0.1</code> <code>UseOpenTelemetry()</code>, emitting OpenTelemetry GenAI Semantic Conventions <code>v1.36.0</code> (experimental) on source <code>Experimental.Microsoft.Extensions.AI</code> (operation, provider, model, input/output tokens, duration, streaming timing).</li>
  <li><strong>Privacy-First Default &amp; Recursive Scrubbing:</strong> <code>Hemou:Observability:CaptureGenAiContent</code> defaults to <code>false</code>. <code>SensitiveDataScrubbingProcessor</code> (spans) and <code>SensitiveLogScrubbingProcessor</code> (logs) recursively scrub <code>Authorization</code> headers, cookies, API keys, and JWT-looking tokens before telemetry leaves the process.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Api/ObservabilityServiceRegistration.cs",
          "src/Hemou.Api/SensitiveDataScrubbingProcessor.cs",
          "src/Hemou.Api/SensitiveLogScrubbingProcessor.cs",
          "src/Hemou.Infrastructure/Observability/ObservabilityOptions.cs"
        ]
      },
      {
        heading: "4. 76-Question Golden Dataset, Honest MetricOutcomes & CI Eval Smoke Gate",
        bodyHtml: `
<p><code>EvaluationRunner</code> evaluates retrieval, metadata extraction, abstention, and ACL isolation against <code>eval/golden-dataset.json</code> (originally 52 questions in M6, expanded to version <code>1.2.0</code> with <strong>76 verified golden questions</strong> across US-1..US-5, Abstention, ACL, and Track B API/Code/Routing/ACL/Graph), backed by deterministic fixtures <code>eval/fixtures/frozen-embeddings.json</code> and <code>eval/fixtures/m2-sample-spec.pdf</code>:</p>
<ul>
  <li><strong>Honest <code>MetricOutcome</code> State Machine (<code>M6-A4</code>, <code>X-07</code>):</strong> <code>MetricValue</code> distinguishes <code>Passed</code>, <code>Failed</code>, <code>Unmeasured</code>, and <code>Diagnostic</code>—enforcing as a domain invariant that <code>Unmeasured</code> metrics (<code>faithfulness</code>, <code>relevance</code>, <code>cpu_p95_ttft_seconds</code>, <code>token_cost</code>, <code>llm_judge_score</code> in smoke mode) carry <code>null</code> value and can <strong>never</strong> be reported as <code>Passed</code>. Local/nightly <code>Full</code> runs mark <code>llama3.2:3b</code> judge scores as <code>Diagnostic</code> until calibrated against human labels.</li>
  <li><strong>CI <code>eval-smoke</code> Gate (<code>.github/workflows/ci.yml</code>):</strong> runs <code>EvaluationSmokeIntegrationTests</code> on every PR without Ollama using frozen embeddings, verifying <code>recall_at_10</code> (&ge;0.85), <code>mrr</code> (&ge;0.70), <code>context_precision</code> (&ge;0.75), <code>context_recall</code> (&ge;0.85), <code>citation_precision</code> (&ge;0.90), <code>abstention_accuracy</code> (&ge;0.90), <code>field_accuracy</code> (&ge;0.95), <code>unauthorized_results</code> (0), and <code>reingest_unchanged_embedding_calls</code> (0)—all <code>1.00</code> / <code>0</code> in <code>docs/evaluation-report.md</code> (5,076 ms run), while LLM metrics stay honestly <code>Unmeasured</code>.</li>
  <li><strong>Message Feedback (<code>FR-CHAT-5</code>):</strong> <code>POST /api/chat/messages/{id}/feedback</code> persists <code>Feedback</code> (<code>ThumbsUp</code>/<code>ThumbsDown</code>, <code>ReasonTag</code>, note) via <code>SubmitFeedbackCommand</code> on assistant messages.</li>
</ul>
        `,
        codeRefs: [
          "eval/golden-dataset.json",
          "eval/fixtures/frozen-embeddings.json",
          "eval/fixtures/m2-sample-spec.pdf",
          "src/Hemou.Domain/Evaluation/MetricValue.cs",
          "src/Hemou.Infrastructure/Evaluation/EvaluationRunner.cs",
          "docs/evaluation-report.md",
          ".github/workflows/ci.yml"
        ]
      }
    ],
    codeTrace: [
      { path: "src/Hemou.Infrastructure/Outbox/OutboxUnitOfWorkDecorator.cs", role: "Persists versioned integration events in the same NpgsqlTransaction before CommitAsync" },
      { path: "src/Hemou.Infrastructure/Outbox/OutboxDispatcherService.cs", role: "FOR UPDATE SKIP LOCKED batch dispatcher with claim lease and DEAD_LETTER retry ceiling" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0010_outbox_and_audit.sql", role: "Defines outbox tables, fixed genesis row, append-only triggers, and separated audit_payloads" },
      { path: "src/Hemou.Infrastructure/Audit/AuditOutboxConsumer.cs", role: "Acquires pg_advisory_xact_lock, dedupes atomically, and appends head+1 hash-chained entries" },
      { path: "src/Hemou.Domain/Audit/AuditCanonicalSerializer.cs", role: "Length-prefixed UTF-8 canonical SHA-256 serializer v1 with UTC-microsecond timestamps" },
      { path: "src/Hemou.Domain/Audit/AuditChainVerifier.cs", role: "Verifies sequence contiguity, hash linkage, surviving payload digests, and ValidPayloadExpired" },
      { path: "src/Hemou.Infrastructure/Audit/AuditRetentionWorker.cs", role: "Deletes expired audit_payloads rows and appends RetentionPayloadPurged under advisory lock" },
      { path: "src/Hemou.Infrastructure/Audit/RegexAndFieldPiiRedactor.cs", role: "Redacts M2 IsPersonalData fields and Hemou:Audit:PiiPatterns across JSON and text" },
      { path: "src/Hemou.Application/Audit/ExportAuditEntriesQueryHandler.cs", role: "Exports PII-redacted JSON/CSV with spreadsheet formula-injection neutralization" },
      { path: "src/Hemou.Api/SensitiveDataScrubbingProcessor.cs", role: "OTel span processor scrubbing Authorization, cookies, and JWT patterns with CaptureGenAiContent=false" },
      { path: "src/Hemou.Infrastructure/Evaluation/EvaluationRunner.cs", role: "Runs deterministic Smoke (frozen embeddings) and Full evals with Unmeasured/Diagnostic honesty" },
      { path: "docs/evaluation-report.md", role: "Verified v1.0.0 smoke run metrics over all 76 questions in eval/golden-dataset.json" }
    ],
    quiz: [
      {
        id: "m07-q1",
        question: "Why does audit.audit_entries allocate sequence_number explicitly as head + 1 under pg_advisory_xact_lock instead of using PostgreSQL BIGSERIAL?",
        options: [
          "PostgreSQL does not allow BIGSERIAL columns on tables in non-public schemas",
          "BIGSERIAL leaves permanent gaps when a transaction rolls back, making it impossible to distinguish a harmless rollback gap from a deleted audit row during contiguity verification",
          "BIGSERIAL values cannot be included in SHA-256 digests",
          "pg_advisory_xact_lock only locks tables that use integer primary keys"
        ],
        correctIndex: 1,
        explanation: "Per ADR-0010 and M6-A1, BIGSERIAL advances even on rolled-back transactions, creating gaps. Explicit head + 1 allocation under pg_advisory_xact_lock guarantees strictly contiguous 0..N sequence numbers from the genesis row.",
        refPath: "docs/adr/0010-transactional-outbox-and-hash-chained-audit.md"
      },
      {
        id: "m07-q2",
        question: "When AuditRetentionWorker purges expired rows from audit.audit_payloads (or DSR deletes payloads with 'AuditPayloadTombstoned'), how does AuditChainVerifier classify those entries?",
        options: [
          "It marks the chain Invalid because the payload JSON is missing",
          "It deletes the corresponding audit.audit_entries rows to keep the table consistent",
          "It reports ValidPayloadExpired ('chain valid; payload expired/unavailable') while still verifying sequence contiguity, hash linkage, and every surviving payload's digest",
          "It skips hash verification for the entire table whenever any payload is null"
        ],
        correctIndex: 2,
        explanation: "Per ADR-0010 and AuditChainVerifier.cs, audit_entries stays immutable (holding payload_digest), while expirable payloads live in audit_payloads. Purged/tombstoned payloads report ValidPayloadExpired while surviving payloads remain digest-verified.",
        refPath: "src/Hemou.Domain/Audit/AuditChainVerifier.cs"
      },
      {
        id: "m07-q3",
        question: "During the deterministic CI eval-smoke gate (EvaluationSmokeIntegrationTests), how are faithfulness, relevance, and cpu_p95_ttft_seconds reported?",
        options: [
          "As Passed with a default score of 1.00 so the CI gate stays green",
          "As Diagnostic using a mock regex judge",
          "As Unmeasured with null value—MetricValue forbids Unmeasured metrics from ever being reported as Passed",
          "They are omitted from the EvalRun JSON payload"
        ],
        correctIndex: 2,
        explanation: "Per ADR-0010, M6-A4, and docs/evaluation-report.md, smoke mode uses frozen embeddings without Ollama; LLM/runtime metrics are explicitly reported as Unmeasured (never Passed), and Full-mode llama3.2:3b judge scores are marked Diagnostic.",
        refPath: "docs/evaluation-report.md"
      },
      {
        id: "m07-q4",
        question: "How does ExportAuditEntriesQueryHandler prevent CSV formula injection when an Admin exports audit entries?",
        options: [
          "It strips all punctuation characters from actor_principal and payload_json",
          "It prefixes any cell beginning with '=', '+', '-', '@', '\\t', or '\\r' with a leading single quote (') and properly quotes RFC 4180 delimiters",
          "It disables CSV export whenever CaptureGenAiContent is false",
          "It base64-encodes every CSV column"
        ],
        correctIndex: 1,
        explanation: "In ExportAuditEntriesQueryHandler.cs (EscapeCsv) and docs/security.md §7, cells starting with '=', '+', '-', '@', '\\t', or '\\r' are neutralized with a leading apostrophe (') before CSV quoting.",
        refPath: "src/Hemou.Application/Audit/ExportAuditEntriesQueryHandler.cs"
      }
    ]
  },

  {
    id: "m08",
    code: "M-08",
    milestone: "M7",
    release: "v0.8.0",
    title: "Enterprise Formats, ParseWorker, Portability & ASVS L2 (M7)",
    subtitle: "Out-of-process Hemou.ParseWorker (Job Objects vs ulimit, why RLIMIT_AS breaks CoreCLR), 7 permissive parsers + .msg L0 policy, shared ArchiveLineageBudget, descendant ACLs, SeaweedFS, Polly v8, epoch-fenced cache, live/restart Admin config, ASVS 4.0.3 L2 & honest 100k benchmarks",
    objectives: [
      "Explain why Hemou.ParseWorker runs out-of-process with Windows Job Objects (fail-closed) and Linux ulimit -d/-t/-f (avoiding RLIMIT_AS because CoreCLR reserves GC virtual address space).",
      "Trace the 7 permissive parsers, the .msg L0 policy (M7-A1), shared ArchiveLineageBudget across ZIP->EML->ZIP nesting, descendant ACL propagation, and multi-IFD TIFF fail-closed pixel guards.",
      "Compare SeaweedFS S3BlobStore portability and config-only AI provider swaps against Polly v8 keyword-only outage fallback, DeadLettered jobs, and epoch-fenced AclAwareRetrievalCache.",
      "Distinguish live vs. restart-required Admin configuration (0012), IPromptGuardrail input/output enforcement, STRIDE + OWASP ASVS 4.0.3 L2 V1–V14 controls, and honest 100k-chunk benchmark passes/misses."
    ],
    diagramIds: ["svg-08-parseworker"],
    screenshots: [
      {
        src: "../screenshots/admin.png",
        caption: "Admin Console (/admin) managing sources, jobs/dead-letter retries, file formats, document types, templates, index profiles, AI providers (secretRef only), and live settings (US-6)"
      }
    ],
    decisionIds: ["ADR-0011", "X-02", "X-05", "X-06", "X-07", "X-09"],
    sections: [
      {
        heading: "1. Out-of-Process Hemou.ParseWorker, 7 Parsers, ArchiveLineageBudget & Descendant ACLs",
        bodyHtml: `
<p>Parsing untrusted Office XML, emails, and nested archives inside the API process risks OOM kills and parser-crash outages. M7 isolates parsing into <code>Hemou.ParseWorker</code> (<code>IsolatedParseWorkerClient.cs</code>, <code>ADR-0011</code>):</p>
<ul>
  <li><strong>Fail-Closed OS Resource Limits:</strong> on Windows, <code>WindowsJobObject</code> enforces job memory, CPU rate, and kill-on-close—if <code>SetInformationJobObject</code> or <code>AssignProcessToJobObject</code> fails, the worker is killed and parsing <strong>fails closed</strong>. On Linux/macOS, the worker runs under <code>ulimit -d</code> (data segment), <code>ulimit -t</code> (CPU seconds), and <code>ulimit -f</code> (file size); <strong><code>RLIMIT_AS</code> (<code>ulimit -v</code>) is never used</strong> because CoreCLR reserves large GC virtual address space at startup and fails to boot under it. <code>DOTNET_GCHeapHardLimit</code>, temp-input quota, zero network/DB access, and wall-clock timeouts apply everywhere. Killing the worker mid-parse never takes down <code>Hemou.Api</code>.</li>
  <li><strong>7 Permissive Parsers &amp; <code>.msg</code> L0 Policy (<code>M7-A1</code>, <code>m007-license-scan.md</code>):</strong> <code>DocxParser</code>, <code>XlsxParser</code>, <code>PptxParser</code> (<code>DocumentFormat.OpenXml</code> <code>3.5.1</code> MIT + <code>OfficeZipBudgetGuard</code> checking cumulative expanded bytes), <code>DelimitedTextParser</code> (<code>CsvHelper</code> <code>33.1.0</code> MS-PL/Apache-2.0), <code>HtmlParser</code> (<code>AngleSharp</code> <code>1.11.0</code> MIT, strips scripts/styles), <code>EmailParser</code> (<code>MimeKit</code> <code>5.0.0</code> MIT), and <code>StructuredDataParser</code> (<code>YamlDotNet</code> <code>18.1.0</code> MIT + BCL JSON/XML with DTD prohibited). Outlook <code>.msg</code> files stay at <strong>L0</strong> (stored + downloadable, not parsed) because <code>MsgReader</code> pulled MPL-licensed transitives (<code>OpenMcdf</code> <code>MPL-2.0</code> / <code>UTF.Unknown</code> <code>MPL-1.1</code>).</li>
  <li><strong>Shared <code>ArchiveLineageBudget</code> &amp; Descendant ACLs (<code>0013</code>):</strong> <code>ZipArchiveHandler</code> and <code>EmailParser</code> share one cumulative <code>ArchiveLineageBudget</code> (<code>MaxDepth</code>, <code>MaxEntryCount</code>, <code>MaxUncompressedBytes</code>, <code>MaxCompressionRatio</code>, canonical path-traversal guard) across alternating containers like <code>ZIP &rarr; EML &rarr; ZIP</code> so nesting cannot reset limits. Extracted child <code>Document</code>s record <code>parent_document_id</code>, copy the parent ACL without widening, and receive parent ACL updates in the same UoW (with read paths verifying ancestor ACLs as defense in depth).</li>
  <li><strong>Multi-IFD TIFF Guard &amp; Live OCR Toggle:</strong> <code>ImageOcrParser</code> checks PNG/JPEG/multi-IFD TIFF dimensions up to <code>MaxPages</code> against <code>MaxPixels</code> and <strong>fails closed</strong> when dimensions cannot be read. With <code>Hemou:Ocr:Enabled = false</code> (default), scanned PDFs/images stay <code>NeedsOcr</code>; flipping OCR on live via Admin settings (backed by an optional concurrency-1 OCR worker profile) lets <code>POST /api/admin/reprocess</code> index stored originals without code changes.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.ParseWorker/Program.cs",
          "src/Hemou.ParseWorker/OfficeZipBudgetGuard.cs",
          "src/Hemou.ParseWorker/ZipArchiveHandler.cs",
          "src/Hemou.ParseWorker/EmailParser.cs",
          "src/Hemou.Infrastructure/Knowledge/Parsing/IsolatedParseWorkerClient.cs",
          "src/Hemou.Infrastructure/Knowledge/Parsing/WindowsJobObject.cs",
          "src/Hemou.Infrastructure/Knowledge/Ocr/ImageOcrParser.cs",
          "src/Hemou.Infrastructure/Persistence/Migrations/0013_archive_lineage_and_dead_letter.sql",
          "docs/plans/m007-license-scan.md"
        ]
      },
      {
        heading: "2. Portability, Polly v8 Outage Fallback & Epoch-Fenced Retrieval Cache",
        bodyHtml: `
<ul>
  <li><strong>SeaweedFS <code>S3BlobStore</code> &amp; Config-Only AI Swaps (<code>M7-A2</code>, <code>NFR-PORT-1</code>):</strong> M7 reuses M1's <code>S3BlobStore</code> and <code>Hemou:BlobStore</code> config against <strong>SeaweedFS</strong> (<code>Apache-2.0</code>, <code>--profile s3</code>)—MinIO (<code>AGPL-3.0</code>) is excluded. <code>Hemou:Ai:Provider</code> switches among <code>Ollama</code>, <code>AzureOpenAI</code>, <code>OpenAI</code>, and <code>CopilotSdk</code> (chat-only adapter stripping tools via <code>ICopilotSdkChatBridge</code>, shipping fail-closed <code>NotConfiguredCopilotChatBridge</code> until a real SDK bridge is wired) with zero code changes and without altering the embedding space (<code>qwen3-embedding:0.6b</code>, 1024-d).</li>
  <li><strong>Polly v8 Resilience &amp; Keyword-Only Outage Fallback:</strong> <code>HemouResiliencePipelines</code> / <code>ResilientChatClient</code> wrap outbound AI calls with bounded retries, circuit breakers, and timeouts. When the embedding provider circuit opens or fails, hybrid search degrades gracefully to <strong>authorized keyword-only FTS retrieval</strong> (<code>0</code> vector calls) while preserving SQL ACL pre-filters. Poison <code>IngestionJob</code>s increment <code>retry_count</code> and transition to <code>DeadLettered</code> at <code>MaxJobRetries</code> (retryable via <code>POST /api/admin/jobs/{id}/retry</code>).</li>
  <li><strong>Epoch-Fenced <code>AclAwareRetrievalCache</code> (Default Off, <code>X-09</code>):</strong> cache keys bind caller principals plus index/profile/model versions. <code>CacheInvalidatingRetrievalProjectionWriter</code> bumps the cache epoch <strong>before</strong> projection writes and <code>OutboxUnitOfWorkDecorator</code> bumps it again <strong>after commit</strong>. Queries capture <code>CurrentEpoch</code> before reading and publish via <code>TrySet(key, value, expectedEpoch)</code> under one lock—rejecting stale late publications after an ACL revocation. Because the epoch is per-instance, <code>RetrievalCacheEnabled</code> defaults to <code>false</code> for multi-instance safety.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Knowledge/Storage/S3BlobStore.cs",
          "src/Hemou.Infrastructure/Ai/GitHubCopilotChatAdapter.cs",
          "src/Hemou.Infrastructure/Resilience/HemouResiliencePipelines.cs",
          "src/Hemou.Infrastructure/Resilience/ResilientChatClient.cs",
          "src/Hemou.Infrastructure/Caching/AclAwareRetrievalCache.cs",
          "src/Hemou.Infrastructure/Caching/CacheInvalidatingRetrievalProjectionWriter.cs"
        ]
      },
      {
        heading: "3. Live vs. Restart-Required Admin Config, IPromptGuardrail & OWASP ASVS L2",
        bodyHtml: `
<ul>
  <li><strong>Admin Contract &amp; Live Reload Semantics (<code>0012_admin_configuration.sql</code>, <code>m007-admin-api-contract.md</code>):</strong> every <code>/api/admin/*</code> endpoint requires <code>RequireAdmin</code> (<code>403</code> non-Admin), validates input, and emits <code>AdminChangeAuditedV1</code> inside the same DB transaction. <code>sources</code>, <code>formats</code>, <code>document-types</code> (rejecting <code>Document.ForbiddenMetadataKeys</code>), <code>templates</code>, and <code>settings</code> apply <strong>live</strong> via <code>IAdminConfigurationSnapshotProvider</code> (appsettings baseline merged with DB overrides, refreshed on commit and every 30s). <code>ai-providers</code> (returning <code>secretRef</code> + <code>hasSecret</code> only—never raw API keys) and <code>index-profiles</code> require <strong>service restart</strong> (and re-indexing if embedding dimensions change).</li>
  <li><strong><code>IPromptGuardrail</code> &amp; Security Hardening (<code>NFR-SEC-1</code>, <code>NFR-SEC-2</code>):</strong> <code>InputOutputPromptGuardrail</code> evaluates both incoming user prompts and outgoing LLM tokens at the streaming boundary in <code>StreamChatReplyHandler</code>, backed by <code>PromptInjectionRedTeamTests</code> (16 direct/indirect injection cases). <code>SecurityHeadersMiddleware</code> emits strict CSP, <code>nosniff</code>, <code>X-Frame-Options: DENY</code>, <code>Referrer-Policy</code>, <code>Permissions-Policy</code>, and optional HSTS; ASP.NET Core rate limiting enforces stricter chat/upload buckets returning <code>429</code> + <code>Retry-After</code>.</li>
  <li><strong>STRIDE &amp; Pinned OWASP ASVS 4.0.3 Level 2 Matrix (<code>docs/security.md</code> §8–§9):</strong> dispositions every chapter <strong>V1–V14</strong> (noting V2 password/MFA delegated to OIDC IdP and V13.3/13.4 SOAP/GraphQL N/A) and maps each applicable control to concrete automated evidence across M0–M7.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Persistence/Migrations/0012_admin_configuration.sql",
          "src/Hemou.Infrastructure/Admin/AdminConfigurationSnapshotProvider.cs",
          "src/Hemou.Api/Endpoints/AdminEndpoints.cs",
          "src/Hemou.Infrastructure/Security/InputOutputPromptGuardrail.cs",
          "src/Hemou.Api/Middleware/SecurityHeadersMiddleware.cs",
          "tests/Hemou.Security.Tests/PromptInjectionRedTeamTests.cs",
          "docs/plans/m007-admin-api-contract.md",
          "docs/security.md"
        ]
      },
      {
        heading: "4. Honest 100k-Chunk PRD Benchmarks (Passes & Accepted Misses)",
        bodyHtml: `
<p>Measured in <code>tests/Hemou.Performance.Tests/PrdPerformanceBenchmarkTests.cs</code> on a 6-core/12-thread i7-10750H host under a <strong>4.81 GB Docker Desktop RAM cap</strong> over <strong>100,000 distinct 1024-d chunks</strong> (<code>docs/plans/m007-benchmark-report.md</code>, <code>X-07</code>):</p>
<table>
  <thead>
    <tr><th>Benchmark Workload</th><th>Measured Result</th><th>PRD Target</th><th>Honest Outcome</th></tr>
  </thead>
  <tbody>
    <tr><td>100k-chunk DB-only search (<code>c=1</code>)</td><td>p50 42.12 ms / p95 <strong>108.25 ms</strong></td><td>p95 <code>&lt; 500 ms</code></td><td><strong>PASS</strong></td></tr>
    <tr><td>100k-chunk DB + app pipeline (<code>c=1</code>, synthetic query vec)</td><td>p50 43.34 ms / p95 <strong>100.03 ms</strong></td><td>p95 <code>&lt; 500 ms</code></td><td><strong>PASS</strong> (excl. Ollama)</td></tr>
    <tr><td>100k-chunk DB-only search (<code>c=4</code>)</td><td>p50 180.46 ms / p95 <strong>520.20 ms</strong></td><td>p95 <code>&lt; 500 ms</code></td><td><strong>MISS (+20.2 ms)</strong></td></tr>
    <tr><td>100k-chunk DB + app pipeline (<code>c=4</code>, synthetic query vec)</td><td>p50 166.01 ms / p95 <strong>245.65 ms</strong></td><td>p95 <code>&lt; 500 ms</code></td><td><strong>PASS</strong> (excl. Ollama)</td></tr>
    <tr><td>Warm CPU TTFT (<code>llama3.2:3b</code>, <code>num_ctx 4096</code>, 20 samples)</td><td>p50 2.85 s / p95 <strong>3.52 s</strong> (cold load 263.84 s)</td><td>p95 <code>&lt; 8 s</code></td><td><strong>PASS</strong></td></tr>
    <tr><td>In-process parse + chunk (100 PDF pages)</td><td><strong>20,734.3 pages/min</strong> (289.4 ms)</td><td><code>&ge; 50 pages/min</code></td><td><strong>PASS</strong></td></tr>
    <tr><td>Full-pipeline ingestion (ParseWorker + CPU Ollama embed + PG)</td><td><strong>36.7 pages/min</strong> (10 HTML paras)</td><td><code>&ge; 50 pages/min</code></td><td><strong>MISS (CPU embed-bound)</strong></td></tr>
  </tbody>
</table>
<blockquote><strong>Coordinator Acceptance:</strong> the <code>c=4</code> DB-only <strong>520.20 ms</strong> miss and CPU embedding-bound <strong>36.7 pages/min</strong> ingestion miss remain explicitly recorded as misses on the 4.81 GB CPU reference host—proving GPU or hosted embeddings are required to hit &ge; 50 pages/min end-to-end.</blockquote>
        `,
        codeRefs: [
          "tests/Hemou.Performance.Tests/PrdPerformanceBenchmarkTests.cs",
          "docs/plans/m007-benchmark-report.md",
          "docs/adr/0011-provider-portability-and-resilience.md"
        ]
      }
    ],
    codeTrace: [
      { path: "src/Hemou.ParseWorker/Program.cs", role: "Isolated worker host executing 7 permissive parsers + ZIP extractor outside Hemou.Api" },
      { path: "src/Hemou.Infrastructure/Knowledge/Parsing/WindowsJobObject.cs", role: "Windows Job Object memory/CPU/kill-on-close enforcement failing closed on assignment error" },
      { path: "src/Hemou.Infrastructure/Knowledge/Parsing/IsolatedParseWorkerClient.cs", role: "Launches ParseWorker with platform limits (ulimit -d/-t/-f on Linux, never RLIMIT_AS) and lineage budgets" },
      { path: "src/Hemou.Application/Knowledge/Parsing/ArchiveLineageBudget.cs", role: "Shared cumulative depth, entry count, and uncompressed byte budget across ZIP->EML->ZIP nesting" },
      { path: "src/Hemou.Infrastructure/Knowledge/Ocr/ImageOcrParser.cs", role: "PNG/JPEG/multi-IFD TIFF fail-closed pixel guard + live OCR enablement path" },
      { path: "src/Hemou.Infrastructure/Knowledge/Storage/S3BlobStore.cs", role: "Existing M1 S3 adapter verified against Apache-2.0 SeaweedFS (zero MinIO)" },
      { path: "src/Hemou.Infrastructure/Resilience/ResilientChatClient.cs", role: "Polly v8 resilient chat wrapper complementing keyword-only FTS outage fallback" },
      { path: "src/Hemou.Infrastructure/Caching/AclAwareRetrievalCache.cs", role: "Epoch-fenced ACL-scoped retrieval cache (default off) preventing late stale publication" },
      { path: "src/Hemou.Infrastructure/Admin/AdminConfigurationSnapshotProvider.cs", role: "Live-reloads sources, formats, doc types, templates, and settings while keeping AI/profile changes restart-gated" },
      { path: "src/Hemou.Infrastructure/Security/InputOutputPromptGuardrail.cs", role: "Direct and indirect prompt-injection input + output guardrail evaluated at chat streaming boundary" },
      { path: "docs/plans/m007-benchmark-report.md", role: "Honest 100k-chunk benchmark report recording passes and accepted CPU/concurrency misses" },
      { path: "docs/security.md", role: "STRIDE threat model (§8) and pinned OWASP ASVS 4.0.3 Level 2 V1–V14 matrix (§9)" }
    ],
    quiz: [
      {
        id: "m08-q1",
        question: "Why does IsolatedParseWorkerClient use ulimit -d/-t/-f on Linux and NEVER RLIMIT_AS (ulimit -v) for Hemou.ParseWorker?",
        options: [
          "RLIMIT_AS is only supported on Windows Server",
          "CoreCLR reserves large virtual address space for its GC heap at startup and fails to initialize under RLIMIT_AS, so Linux uses data-segment/CPU/file limits plus DOTNET_GCHeapHardLimit",
          "RLIMIT_AS disables ZIP decompression streams",
          "ulimit -v bypasses ArchiveLineageBudget"
        ],
        correctIndex: 1,
        explanation: "Per ADR-0011, CoreCLR reserves virtual address space up front for the GC and fails to start under RLIMIT_AS (ulimit -v). Linux/macOS use ulimit -d/-t/-f plus DOTNET_GCHeapHardLimit, while Windows uses fail-closed Job Objects.",
        refPath: "docs/adr/0011-provider-portability-and-resilience.md"
      },
      {
        id: "m08-q2",
        question: "Why are Outlook .msg files stored only at L0 (downloadable original, not parsed) in M7?",
        options: [
          "MimeKit cannot decode UTF-8 text attachments",
          "The available .msg parser (MsgReader) pulled MPL-licensed transitive dependencies (OpenMcdf MPL-2.0 / UTF.Unknown MPL-1.1), violating M7's strict MIT/Apache-2.0/BSD/MS-PL active-parser policy",
          "PostgreSQL text arrays reject .msg filenames",
          ".msg files always exceed MaxUploadBytes"
        ],
        correctIndex: 1,
        explanation: "Per ADR-0011, M7-A1, and docs/plans/m007-license-scan.md, Hemou dropped MsgReader due to MPL transitive dependencies and retains .msg at L0 until an approved permissive exception or parser exists.",
        refPath: "docs/plans/m007-license-scan.md"
      },
      {
        id: "m08-q3",
        question: "How does AclAwareRetrievalCache prevent an in-flight search query from caching a document whose ACL was concurrently revoked?",
        options: [
          "It clears the entire PostgreSQL database cache on every HTTP GET",
          "It captures CurrentEpoch before querying Postgres, bumps the epoch before projection writes AND after UoW commit, and rejects TrySet(key, value, expectedEpoch) under a shared lock if the epoch changed",
          "It encrypts cached chunks with the user's JWT signature",
          "It enables RetrievalCacheEnabled=true by default across multi-instance clusters"
        ],
        correctIndex: 1,
        explanation: "Per ADR-0011 §4, CacheInvalidatingRetrievalProjectionWriter bumps the epoch before writes and the UoW bumps it after commit; TrySet verifies expectedEpoch under one lock, and RetrievalCacheEnabled defaults to false because the epoch is per-instance.",
        refPath: "src/Hemou.Infrastructure/Caching/AclAwareRetrievalCache.cs"
      },
      {
        id: "m08-q4",
        question: "Which M7 Admin configuration changes take effect LIVE via IAdminConfigurationSnapshotProvider, and which require a service restart?",
        options: [
          "AI providers and index profiles apply live; file formats and settings require restart",
          "Sources, formats, document types, templates, and settings apply live; AI providers and index profiles take effect on restart (and profile embedding changes require re-indexing)",
          "Every Admin route requires a full Docker Compose rebuild",
          "Only OCR settings apply live; all other routes are read-only"
        ],
        correctIndex: 1,
        explanation: "Per docs/plans/m007-admin-api-contract.md §3 and ADR-0011 §4a, sources, formats, document-types, templates, and settings reload live via the versioned snapshot provider, whereas ai-providers and index-profiles require restart so embedding spaces never drift silently.",
        refPath: "docs/plans/m007-admin-api-contract.md"
      }
    ]
  },

  {
    id: "m09",
    code: "M-09",
    milestone: "M8",
    release: "v0.8.1",
    title: "Track B: Software Knowledge & AST Code Indexing (M8)",
    subtitle: "Independent SoftwareKnowledge bounded context, hardened bounded git CLI over LibGit2Sharp, Roslyn + TreeSitter.DotNet 1.3.0 syntax-only AST parsing, CodeChunker MaxTokens cap, code profile (768-d, simple FTS, pg_trgm), offline snapshots & monotonic acl_version",
    objectives: [
      "Justify why SoftwareKnowledge (software_knowledge.*) is modeled as its own bounded context separate from Knowledge (knowledge.*).",
      "Explain why GitRepositoryConnector uses a hardened, bounded git CLI subprocess ({repositoryId:N}.git cache, origin re-pinning, disabled hooks/filters/LFS/submodules, partial fetch quotas) instead of LibGit2Sharp.",
      "Compare syntax-only RoslynCSharpAstParser and TreeSitterAstParser (TreeSitter.DotNet 1.3.0 win-x64 + linux-x64), CodeChunker's hard MaxTokens cap, and the code profile (simple FTS, partial vector(768) HNSW, pg_trgm).",
      "Trace offline immutable commit snapshots (repo/path:Lx-Ly@commit), monotonic acl_version anti-resurrection in retrieval.code_repository_acls, and 0-embedding ACL-only sync across the 3 synthetic sample repos."
    ],
    diagramIds: ["svg-01-layers", "svg-04-hybrid-router"],
    screenshots: [],
    decisionIds: ["ADR-0012", "X-02", "X-03", "X-04"],
    sections: [
      {
        heading: "1. Separate SoftwareKnowledge Bounded Context & Hardened Bounded git CLI",
        bodyHtml: `
<p>Track B launches software engineering knowledge in M8 (<code>ADR-0012</code>; note <code>M008-code-knowledge-track-b.md</code> / <code>CHANGELOG.md</code> designate the milestone release tag <code>v0.9.0</code>):</p>
<ul>
  <li><strong>Why Its Own Bounded Context (<code>0014_software_knowledge_schema.sql</code>):</strong> source code evolves by Git commit SHA, repository ACLs, and AST symbol hierarchies rather than enterprise document revisions (<code>Drawing</code>, <code>TechnicalSpecification</code>, <code>Certificate</code>). <code>SoftwareKnowledge</code> owns <code>software_knowledge.*</code> (<code>code_repositories</code>, <code>code_snapshots</code>, <code>code_units</code>, <code>code_symbols</code>), never touches <code>knowledge.*</code>, and integrates with <code>Retrieval</code> solely via context-neutral <code>SourceIdentityDto</code> / <code>CodeChunkLocatorDto</code> and outbox contracts (<code>CodeUnitIndexedV1</code>, <code>CodeUnitRemovedV1</code>, <code>RepositoryAclChangedV1</code>).</li>
  <li><strong>Hardened Bounded <code>git</code> CLI Over <code>LibGit2Sharp</code> (<code>M8-A1</code>):</strong> <code>GitRepositoryConnector</code> avoids native <code>LibGit2Sharp</code> binding and partial-fetch gaps by invoking a tightly sandboxed <code>git</code> CLI subprocess:
    <ul>
      <li><strong>Cache &amp; Origin Re-Pinning:</strong> bare repositories are keyed by collision-proof <code>{repositoryId:N}.git</code> (never sanitized repo names), and <code>remote.origin.url</code> is re-pinned before every fetch so a cached directory can never serve objects for another repo's ACL.</li>
      <li><strong>Untrusted-Repo Neutralization:</strong> hooks (<code>core.hooksPath</code> pointed at an empty dir), smudge/clean filters, automatic submodules, LFS pointers, and credential helpers are disabled; global/system Git config is isolated via empty config files; committed blobs are read via <code>git cat-file --batch</code> without a working-tree checkout.</li>
      <li><strong>Partial Fetch &amp; Quotas:</strong> uses <code>--filter=blob:limit=...</code> (with bounded fallback), enforces <code>MaxRepoBytes</code>, <code>MaxObjectBytes</code>, <code>MaxDownloadBytes</code>, <code>MaxWorkspaceDiskBytes</code>, <code>MaxFileCount</code>, <code>MaxFileSizeBytes</code>, and <code>SyncTimeoutSeconds</code>, and resolves tokens from <code>CredentialSecretName</code> (redacted by <code>CredentialRedactor</code>).</li>
    </ul>
  </li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Persistence/Migrations/0014_software_knowledge_schema.sql",
          "src/Hemou.Domain/SoftwareKnowledge/Repository.cs",
          "src/Hemou.Domain/SoftwareKnowledge/CodeUnit.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Git/GitRepositoryConnector.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Git/GitProcessRunner.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Git/CredentialRedactor.cs"
        ]
      },
      {
        heading: "2. Syntax-Only AST Parsing, CodeChunker Cap & code Index Profile",
        bodyHtml: `
<ul>
  <li><strong>Syntax-Only AST Parsers (Zero Build/Execution):</strong> C# uses <code>Microsoft.CodeAnalysis.CSharp</code> (Roslyn, MIT) in syntax-only mode—never running MSBuild targets or scripts. TypeScript, JavaScript, Python, and Go use <code>TreeSitterAstParser</code> backed by <code>TreeSitter.DotNet</code> <code>1.3.0</code> (MIT, zero transitive dependencies, verified on both <code>win-x64</code> and <code>linux-x64</code>; lexer/line chunking is explicitly <code>DEGRADED</code> and never satisfies AST acceptance criteria).</li>
  <li><strong><code>CodeChunker</code> Hard <code>MaxTokens</code> Cap:</strong> emits symbol-aware chunks (<code>repo · path · signature · body</code>) and splits any window or overlong single line that still exceeds <code>MaxTokens</code> into bounded segments so every emitted chunk respects the embedding window.</li>
  <li><strong><code>code</code> Index Profile (<code>0015_retrieval_source_identity_and_code_profile.sql</code>, <code>X-04</code>):</strong> configures <code>FullTextConfig = "simple"</code> (preserving identifiers like <code>OrderValidator</code> or <code>FindByIdAsync</code> without English stemming), a <code>pg_trgm</code> GIN index (<code>ix_code_symbols_fqn_trgm</code>) on <code>code_symbols.fully_qualified_name</code>, and a partial <code>vector(768)</code> HNSW index (<code>ix_retrieval_chunks_code_hnsw</code>)—enforcing strict per-profile embedding dimension isolation against <code>docs</code> (<code>1024</code> dims) on both indexing and query.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/SoftwareKnowledge/Parsing/RoslynCSharpAstParser.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Parsing/TreeSitterAstParser.cs",
          "src/Hemou.Application/SoftwareKnowledge/CodeChunker.cs",
          "src/Hemou.Infrastructure/Persistence/Migrations/0015_retrieval_source_identity_and_code_profile.sql",
          "src/Hemou.Infrastructure/Retrieval/PostgresCodeProjectionWriter.cs"
        ]
      },
      {
        heading: "3. Offline Snapshots, Monotonic acl_version Guard & 3 Synthetic Repos",
        bodyHtml: `
<ul>
  <li><strong>Offline Immutable Commit Snapshots (<code>M8-A5</code>):</strong> committed source files are stored under <code>Hemou:CodeKnowledge:SnapshotRoot</code> (separate from Knowledge's blob store) keyed by <code>(repository_id, commit_sha, relative_path)</code>. Citations in exact format <code>repo/path:Lx-Ly@commit</code> resolve via <code>GET /api/code/snapshots/{repo}/{commit}/{*path}</code> even after later commits modify or delete the file.</li>
  <li><strong>ACL-Only Sync (0 Embeddings) &amp; Monotonic <code>acl_version</code> Guard (<code>M8-A6</code>):</strong> when only <code>AllowedPrincipals</code> change on an unchanged commit, ACLs propagate across <code>code_repositories</code>, <code>code_units</code>, <code>code_symbols</code>, <code>retrieval.chunks</code>, and snapshots with <strong>0 embedding calls</strong>. Because outbox delivery can reorder retries, <code>retrieval.code_repository_acls</code> tracks the highest applied <code>acl_version</code>: <code>RepositoryAclChangedV1</code> only applies when newer, and a delayed <code>CodeUnitIndexedV1</code> with an older version stamps the latest stored principals rather than resurrecting revoked access.</li>
  <li><strong>3 Synthetic Repos &amp; Explicit Chat <code>code</code> Mode:</strong> <code>samples/repos/</code> ships <code>order-service</code> (C#), <code>billing-service</code> (TypeScript/JavaScript), and <code>notification-worker</code> (Python/Go), viewable in Angular Code Explorer (<code>/code</code>) and selectable in M8 chat via the explicit <code>Docs</code> / <code>Code</code> mode toggle.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/SoftwareKnowledge/Persistence/FileSystemCodeSnapshotStore.cs",
          "src/Hemou.Infrastructure/Retrieval/CodeKnowledgeOutboxConsumer.cs",
          "src/Hemou.Api/Endpoints/CodeEndpoints.cs",
          "tests/Hemou.Security.Tests/GitRepositorySecurityAndAclTests.cs",
          "samples/repos/README.md"
        ]
      }
    ],
    codeTrace: [
      { path: "src/Hemou.Infrastructure/SoftwareKnowledge/Git/GitRepositoryConnector.cs", role: "Bounded hardened git CLI sync with {repositoryId:N}.git cache, origin re-pinning, and quotas" },
      { path: "src/Hemou.Infrastructure/SoftwareKnowledge/Parsing/RoslynCSharpAstParser.cs", role: "Syntax-only Roslyn parser extracting C# types, methods, signatures, doc comments, and line ranges" },
      { path: "src/Hemou.Infrastructure/SoftwareKnowledge/Parsing/TreeSitterAstParser.cs", role: "TreeSitter.DotNet 1.3.0 AST parser for TypeScript, JavaScript, Python, and Go (win-x64/linux-x64)" },
      { path: "src/Hemou.Application/SoftwareKnowledge/CodeChunker.cs", role: "Symbol-aware code chunker enforcing hard MaxTokens splitting on oversized lines/windows" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0014_software_knowledge_schema.sql", role: "Creates software_knowledge tables, acl_version, and pg_trgm ix_code_symbols_fqn_trgm" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0015_retrieval_source_identity_and_code_profile.sql", role: "Adds source_context, code_locator, partial vector(768) HNSW, and retrieval.code_repository_acls" },
      { path: "src/Hemou.Infrastructure/Retrieval/CodeKnowledgeOutboxConsumer.cs", role: "Applies CodeUnitIndexed/Removed/RepositoryAclChanged with monotonic acl_version anti-resurrection" },
      { path: "src/Hemou.Infrastructure/SoftwareKnowledge/Persistence/FileSystemCodeSnapshotStore.cs", role: "Stores offline immutable commit snapshots backing repo/path:Lx-Ly@commit previews" },
      { path: "tests/Hemou.Security.Tests/GitRepositorySecurityAndAclTests.cs", role: "Verifies malicious-repo neutralization and zero-leak ACL-only propagation with 0 embeddings" },
      { path: "docs/adr/0012-track-b-software-knowledge-and-ast-indexing.md", role: "Authoritative M8 ADR for SoftwareKnowledge, bounded git CLI, AST parsing, and code profile" }
    ],
    quiz: [
      {
        id: "m09-q1",
        question: "Why does GitRepositoryConnector key its bare cache by {repositoryId:N}.git and re-pin remote.origin.url before every fetch?",
        options: [
          "Because Windows paths cannot contain forward slashes",
          "To prevent sanitized-name collisions or stale remote URLs from letting a cached bare repo serve another repository's objects under the wrong ACL",
          "Because LibGit2Sharp requires GUID filenames",
          "To force git to run repository hooks on every fetch"
        ],
        correctIndex: 1,
        explanation: "Per ADR-0012 §2, keying by collision-proof {repositoryId:N}.git and re-pinning remote.origin.url before every fetch guarantees one repository's cache can never serve another repository's objects under a different ACL.",
        refPath: "docs/adr/0012-track-b-software-knowledge-and-ast-indexing.md"
      },
      {
        id: "m09-q2",
        question: "Why does the code index profile use PostgreSQL's 'simple' full-text configuration plus a pg_trgm index instead of 'english' FTS?",
        options: [
          "PostgreSQL 17 removed the 'english' FTS dictionary",
          "English stemming mangles camelCase/snake_case code identifiers (e.g., FindByIdAsync), whereas 'simple' preserves exact identifier tokens and pg_trgm accelerates substring FQN lookups",
          "'simple' FTS automatically generates 768-dimensional embeddings",
          "'simple' FTS bypasses SQL ACL pre-filtering"
        ],
        correctIndex: 1,
        explanation: "Per M008 and ADR-0012 §4, English stemming corrupts programming identifiers, so the code profile uses 'simple' FTS alongside ix_code_symbols_fqn_trgm (pg_trgm) and a partial vector(768) HNSW index.",
        refPath: "src/Hemou.Infrastructure/Persistence/Migrations/0014_software_knowledge_schema.sql"
      },
      {
        id: "m09-q3",
        question: "How does retrieval.code_repository_acls stop an out-of-order outbox retry of CodeUnitIndexedV1 from restoring a principal whose access was just revoked?",
        options: [
          "It disables retries on OutboxDispatcherService for Track B events",
          "It tracks the monotonic repository acl_version in retrieval.code_repository_acls and stamps any delayed older-version CodeUnitIndexedV1 with the newest stored principals rather than downgrading",
          "It joins directly across to software_knowledge.code_repositories at query time",
          "It triggers a full repository re-embedding on every ACL change"
        ],
        correctIndex: 1,
        explanation: "Per M8-A6 and ADR-0012 §5, retrieval.code_repository_acls stores the highest applied acl_version (with zero cross-schema FKs); RepositoryAclChangedV1 ignores older versions and delayed CodeUnitIndexedV1 events apply the latest stored principals.",
        refPath: "src/Hemou.Infrastructure/Retrieval/CodeKnowledgeOutboxConsumer.cs"
      }
    ]
  },

  {
    id: "m10",
    code: "M-10",
    milestone: "M9",
    release: "v0.8.2",
    title: "Track B: API Contracts & Query Router (M9)",
    subtitle: "Pinned OpenAPI 3.0/3.1, AsyncAPI 2.x/3.x & Protobuf (extern alias) parsers, ImmutableSnapshotRefResolver & YamlAliasExpansionGuard, unknown != anonymous, api_specs profile + tombstones, RuleAndLlmQueryRouter, rank-only RRF & M9 benchmark",
    objectives: [
      "Identify the pinned permissive contract parsers (Microsoft.OpenApi v2, ByteBard.AsyncAPI.NET.Readers, protobuf-net.Reflection with extern alias) and content-based ApiContractFileDetector.",
      "Explain how ImmutableSnapshotRefResolver, YamlAliasExpansionGuard, and MaxSchemaDepth prevent SSRF, local file disclosure, symlink escapes, and YAML billion-laughs bombs.",
      "Distinguish EffectiveAuthRequirement's unknown (undeclared) from anonymous (explicit security: []), and trace api_specs (simple FTS, ITextTokenCounter, durable is_deleted tombstones).",
      "Analyze RuleAndLlmQueryRouter (manual -> structured -> deterministic rules -> off-by-default LLM), parallel ACL-pre-filtered branches, rank-only RRF (k=60), and the honest 386.6 ms M9 benchmark."
    ],
    diagramIds: ["svg-04-hybrid-router"],
    screenshots: [
      {
        src: "../screenshots/contracts.png",
        caption: "API Contracts Catalog (/contracts) showing OpenAPI, AsyncAPI, and Protobuf operations, schemas, and explicit Unknown vs. Anonymous effective auth"
      }
    ],
    decisionIds: ["ADR-0013", "X-02", "X-03", "X-04", "X-07"],
    sections: [
      {
        heading: "1. Pinned Contract Parsers, extern alias & Sandboxed $ref/Import Resolution",
        bodyHtml: `
<p>M9 (<code>ADR-0013</code>; designated <code>v0.10.0</code> in <code>M009-api-contracts-query-router.md</code> / <code>CHANGELOG.md</code>) adds machine-readable API contract catalogs inside <code>SoftwareKnowledge</code> (<code>0016_api_contracts_schema.sql</code>), detected by content via <code>ApiContractFileDetector</code> rather than Knowledge's <code>FormatRegistry</code> (<code>M9-A2</code>):</p>
<ul>
  <li><strong>Pinned Permissive Parsers (<code>M9-A1</code>):</strong>
    <ul>
      <li><strong>OpenAPI 3.0 / 3.1 (YAML/JSON):</strong> <code>Microsoft.OpenApi</code> <code>2.13.1</code> + <code>Microsoft.OpenApi.YamlReader</code> <code>2.13.1</code> (MIT; drops legacy 1.x <code>Microsoft.OpenApi.Readers</code>; Swagger 2.0 out of scope).</li>
      <li><strong>AsyncAPI 2.x / 3.x:</strong> <code>ByteBard.AsyncAPI.NET.Readers</code> <code>4.0.0</code> (Apache-2.0; upgrades 2.x to v3 model, mapping 2.x <code>subscribe</code> &rarr; <code>send</code> and <code>publish</code> &rarr; <code>receive</code> per <code>M9-A6</code>).</li>
      <li><strong>Protobuf (<code>.proto</code>):</strong> <code>protobuf-net.Reflection</code> <code>3.4.51</code> (Apache-2.0) consumed via <code>extern alias ProtobufNetReflection;</code> (<code>M9-A9</code>) in <code>ProtobufContractParser.cs</code> and <code>BundleProtoFileSystem.cs</code> to disambiguate <code>Google.Protobuf.Reflection</code> types colliding with transitive <code>Google.Protobuf</code> from <code>Microsoft.ML.Tokenizers</code>.</li>
    </ul>
  </li>
  <li><strong>SSRF, LFI &amp; Billion-Laughs Sandbox (<code>M9-A4</code>, <code>M9-A7</code>, <code>M9-A23</code>):</strong> <code>ImmutableSnapshotRefResolver</code> resolves <code>$ref</code> targets and <code>.proto</code> imports <strong>exclusively</strong> from the in-memory commit snapshot bundle—rejecting absolute paths, all URI schemes (including <code>http:</code>, <code>https:</code>, <code>file:</code>), UNC/network paths, and escaping symlinks/junctions with zero network I/O. <code>YamlAliasExpansionGuard</code> pre-scans YAML events before loading (saturating at <code>MaxExpandedNodes + 1</code> = 200,001 to block billion-laughs and <code>long</code> overflow), while <code>MaxSchemaDepth</code> (32), <code>MaxSpecFileBytes</code> (1 MiB), <code>MaxReferencedFiles</code> (64), <code>MaxTotalReferencedBytes</code> (8 MiB), and <code>ParseTimeoutSeconds</code> (10s) bound expansion.</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Infrastructure/Persistence/Migrations/0016_api_contracts_schema.sql",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/OpenApiContractParser.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/AsyncApiContractParser.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/ProtobufContractParser.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/ImmutableSnapshotRefResolver.cs",
          "src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/YamlAliasExpansionGuard.cs"
        ]
      },
      {
        heading: "2. EffectiveAuthRequirement (unknown != anonymous), api_specs & Tombstones",
        bodyHtml: `
<ul>
  <li><strong><code>unknown</code> Is NEVER <code>anonymous</code> (<code>M9-A5</code>):</strong> <code>EffectiveAuthRequirement</code> models three distinct kinds across <code>SecuritySchemeDefinition</code> (<code>apiKey</code>, <code>http</code> basic/bearer, <code>oauth2</code>, <code>openIdConnect</code>, <code>mutualTLS</code>): <code>requirements</code> (OR-alternatives of AND-combined schemes with scopes), <code>anonymous</code> (ONLY an explicit empty <code>security: []</code> or <code>{}</code> OR-alternative), and <code>unknown</code> (nothing declared—including Protobuf RPCs and mixed secured/unsecured AsyncAPI 2.x servers). Undeclared endpoints are never misreported as public.</li>
  <li><strong><code>api_specs</code> Profile &amp; Canonical <code>ITextTokenCounter</code> (<code>0017</code>, <code>M9-A10</code>, <code>M9-A13</code>, <code>M9-A23</code>):</strong> emits one chunk per operation/channel/RPC/message with <code>FullTextConfig = "simple"</code> (preserving <code>/api/v1/orders/{id}</code> and <code>order.created</code>, plus a <code>Names:</code> line for dotted Protobuf names), <code>vector(768)</code> partial HNSW (<code>ix_retrieval_chunks_api_specs_hnsw</code>), overlap <code>0</code>, and deterministic binary-search truncation to <code>MaxTokens = 512</code> via Knowledge's public <code>Hemou.Application.Knowledge.Contracts.ITextTokenCounter</code> contract (preserving bounded-context isolation).</li>
  <li><strong>Durable <code>is_deleted</code> Tombstones (<code>M9-A11</code>, <code>M9-A12</code>, <code>M9-A22</code>):</strong> <code>ApiContractsOutboxConsumer</code> maintains <code>retrieval.api_contract_acls (api_contract_id, acl_version, allowed_principals, is_deleted)</code>. On <code>ApiContractRemovedV1</code>, it deletes chunks and upserts <code>is_deleted = true</code> instead of deleting the guard row, so a delayed <code>ApiContractIndexedV1</code> retry at <code>AclVersion &lt;= stored</code> can never resurrect deleted/revoked contracts (a re-added file receives a new <code>ApiContractId.New()</code>).</li>
</ul>
        `,
        codeRefs: [
          "src/Hemou.Domain/SoftwareKnowledge/EffectiveAuthRequirement.cs",
          "src/Hemou.Infrastructure/Persistence/Migrations/0017_retrieval_api_specs_profile.sql",
          "src/Hemou.Application/Knowledge/Contracts/ITextTokenCounter.cs",
          "src/Hemou.Infrastructure/Retrieval/ApiContractsOutboxConsumer.cs",
          "src/Hemou.Api/Endpoints/ApiContractEndpoints.cs"
        ]
      },
      {
        heading: "3. RuleAndLlmQueryRouter, Parallel ACL Branches & Rank-Only RRF (k=60)",
        bodyHtml: `
<p><code>RuleAndLlmQueryRouter</code> replaces M3's <code>DocsOnlyQueryRouter</code> and routes automatically across <code>docs</code>, <code>code</code>, and <code>api_specs</code> (<code>M9-A15</code>–<code>M9-A20</code>):</p>
<ol>
  <li><strong>Deterministic-First Precedence:</strong> (1) manual chat <code>scopes</code> override (<code>docs</code>/<code>code</code>/<code>api_specs</code>) always wins; (2) M3 structured-metadata queries route to <code>docs</code> + <code>StructuredPredicates</code>; (3) signal rules match <code>ApiIntent</code> (HTTP verbs/paths, <code>endpoint</code>, <code>payload</code>, <code>OpenAPI</code>), <code>EventIntent</code> (topics, <code>publish</code>/<code>subscribe</code>, <code>AsyncAPI</code>), <code>RpcIntent</code> (<code>proto</code>, <code>grpc</code>), <code>CodeIntent</code> (identifiers, extensions, <code>handler</code>), and <code>DocsIntent</code>; (4) optional LLM classification (<code>EnableLlmClassification = false</code> by default) runs only if no rule fires and falls back deterministically on timeout; (5) empty/ambiguous queries fall back to all permitted profiles (<code>DefaultProfiles</code>).</li>
  <li><strong>Per-Profile ACL Pre-Filter &amp; Rank-Only RRF (<code>k = 60</code>):</strong> <code>HybridSearchQueryHandler</code> embeds the query using each target profile's own embedding model, runs branches in parallel (bounded by <code>MaxConcurrentBranches</code> and <code>PerProfileCandidateLimit</code>) with SQL ACL pre-filtering <strong>before</strong> ranking in every branch and intra-profile reranking, skips partial failing branches gracefully, and fuses across profiles using <strong>rank-only RRF</strong> (<code>&Sigma; 1/(60 + rank)</code>)—never comparing raw cosine similarities or logits across different embedding spaces. Citations carry <code>indexProfile</code> badges and <code>api</code> locators linking to <code>/contracts/{id}</code>.</li>
</ol>
        `,
        codeRefs: [
          "src/Hemou.Application/Retrieval/IQueryRouter.cs",
          "src/Hemou.Infrastructure/Retrieval/RuleAndLlmQueryRouter.cs",
          "src/Hemou.Application/Retrieval/HybridSearchQueryHandler.cs",
          "web/src/app/features/contracts/api-contracts.component.ts"
        ]
      },
      {
        heading: "4. Honest M9 Router Benchmark & Known Sample Parser Issue",
        bodyHtml: `
<ul>
  <li><strong>M9 Router Benchmark (<code>docs/benchmarks/m9-router-benchmark.md</code>, <code>M9-A21</code>):</strong> measured 3-profile Auto-fallback search over <strong>9,000 chunks</strong> (3,000 per profile: 1024-d <code>docs</code>, 768-d <code>code</code> and <code>api_specs</code>; 10% restricted; 200 iterations after 10 warm-ups under concurrent Testcontainers contention) at <strong>p50 202.5 ms</strong> and <strong>p95 386.6 ms</strong> (target <code>&lt; 500 ms</code>), with a peak test-process working set of <strong>147 MB</strong>. Because it used <strong>fake</strong> in-process query embeddings (excluding model inference), it explicitly does <strong>not</strong> claim real-model CPU TTFT or whole-stack 4.8 GB RAM (verified via M7's 3.52 s warm TTFT and M11's JMeter run).</li>
  <li><strong>Documented SharpYaml Sample Issue (<code>M10-A15</code>):</strong> in <code>samples/repos/order-service/contracts/order-api.yaml</code> line 24, SharpYaml rejects the unquoted flow scalar <code>[orders:write]</code> inside <code>YamlAliasExpansionGuard</code>, causing that sample file to be skipped cleanly without poisoning prior valid contracts.</li>
</ul>
        `,
        codeRefs: [
          "docs/benchmarks/m9-router-benchmark.md",
          "samples/repos/order-service/contracts/order-api.yaml",
          "samples/repos/order-service/contracts/order-events.yaml",
          "samples/repos/billing-service/proto/billing.proto"
        ]
      }
    ],
    codeTrace: [
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0016_api_contracts_schema.sql", role: "Creates api_contracts (dependency_fingerprint, NULLS NOT DISTINCT) and api_operations (default unknown auth)" },
      { path: "src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/ImmutableSnapshotRefResolver.cs", role: "Sandboxed $ref/.proto resolver blocking absolute/UNC/URI/symlink escapes with zero network I/O" },
      { path: "src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/YamlAliasExpansionGuard.cs", role: "Pre-scans SharpYaml events with saturating MaxExpandedNodes guard against billion-laughs bombs" },
      { path: "src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/ProtobufContractParser.cs", role: "Parses .proto files via extern alias ProtobufNetReflection::Google.Protobuf.Reflection" },
      { path: "src/Hemou.Domain/SoftwareKnowledge/EffectiveAuthRequirement.cs", role: "Distinguishes requirements, explicit anonymous (security: []), and unknown (never anonymous)" },
      { path: "src/Hemou.Infrastructure/Persistence/Migrations/0017_retrieval_api_specs_profile.sql", role: "Adds api_locator, partial vector(768) api_specs HNSW index, and retrieval.api_contract_acls tombstones" },
      { path: "src/Hemou.Infrastructure/Retrieval/ApiContractsOutboxConsumer.cs", role: "Idempotent consumer enforcing monotonic acl_version and is_deleted tombstones" },
      { path: "src/Hemou.Application/Knowledge/Contracts/ITextTokenCounter.cs", role: "Cross-context token-counting contract enforcing MaxTokens=512 on api_specs chunks" },
      { path: "src/Hemou.Infrastructure/Retrieval/RuleAndLlmQueryRouter.cs", role: "Deterministic-first multi-index query router with off-by-default bounded LLM refinement" },
      { path: "src/Hemou.Application/Retrieval/HybridSearchQueryHandler.cs", role: "Parallel per-profile ACL-pre-filtered hybrid search fused via cross-profile rank-only RRF (k=60)" },
      { path: "tests/Hemou.Security.Tests/ImmutableSnapshotRefResolverSecurityTests.cs", role: "Proves zero network I/O and rejection of file:/http:/UNC/symlink escapes in contract refs" },
      { path: "docs/benchmarks/m9-router-benchmark.md", role: "Honest 386.6 ms p95 3-profile fake-embedding benchmark and scope boundaries (M9-A21)" }
    ],
    quiz: [
      {
        id: "m10-q1",
        question: "Why do ProtobufContractParser.cs and BundleProtoFileSystem.cs declare 'extern alias ProtobufNetReflection;'?",
        options: [
          "To enable reflection-based execution of untrusted C# scripts inside repositories",
          "Because Google.Protobuf (transitive via Microsoft.ML.Tokenizers) defines the same Google.Protobuf.Reflection type names as protobuf-net.Reflection, causing compile-time ambiguity",
          "To allow Protobuf imports to fetch schemas over HTTPS",
          "Because AsyncAPI 3.0 requires protobuf-net runtime serialization"
        ],
        correctIndex: 1,
        explanation: "Per M9-A9 and ProtobufContractParser.cs, Google.Protobuf (pulled in transitively by Microsoft.ML.Tokenizers) collides on Google.Protobuf.Reflection type names, so protobuf-net.Reflection is aliased via Aliases='ProtobufNetReflection' and extern alias.",
        refPath: "src/Hemou.Infrastructure/SoftwareKnowledge/Contracts/ProtobufContractParser.cs"
      },
      {
        id: "m10-q2",
        question: "How does EffectiveAuthRequirement classify an OpenAPI operation when neither the operation nor the root document declares any 'security' block?",
        options: [
          "As Anonymous because OpenAPI defaults omitted security to public access",
          "As Unknown (not declared), keeping it strictly distinct from explicit security: [] (Anonymous)",
          "As MutualTls by default",
          "It rejects the entire OpenAPI file as Malformed"
        ],
        correctIndex: 1,
        explanation: "Per ADR-0013 §3 and M9-A5, missing security declarations map to Unknown ('not declared in the contract') and are never treated as Anonymous unless an explicit empty security: [] or {} alternative is declared.",
        refPath: "docs/adr/0013-api-contract-indexing-and-query-routing.md"
      },
      {
        id: "m10-q3",
        question: "Why does HybridSearchQueryHandler fuse results across docs, code, and api_specs using rank-only RRF (k=60) rather than normalizing raw vector cosine scores or reranker logits?",
        options: [
          "PostgreSQL cannot return floating-point scores from parallel queries",
          "Different index profiles use different embedding models/dimensions (1024-d docs vs 768-d code/api_specs) and FTS configs, so raw similarity scores and intra-branch logits are incomparable across spaces",
          "Rank-only RRF automatically enforces document ACLs without SQL filters",
          "Cross-profile RRF only runs when EnableLlmClassification is true"
        ],
        correctIndex: 1,
        explanation: "Per ADR-0013 §6 and M9-A18/A19, raw cosine similarities and intra-profile reranker logits are uncalibrated across different embedding models and FTS configs. Each branch applies SQL ACL pre-filtering before ranking, and cross-profile fusion uses rank-only RRF (k=60).",
        refPath: "src/Hemou.Application/Retrieval/HybridSearchQueryHandler.cs"
      },
      {
        id: "m10-q4",
        question: "How does retrieval.api_contract_acls prevent a delayed ApiContractIndexedV1 retry from resurrecting a deleted contract in the api_specs index?",
        options: [
          "It deletes the row from retrieval.api_contract_acls immediately on removal",
          "ApiContractRemovedV1 deletes the chunks and upserts a durable tombstone (is_deleted = true, acl_version = GREATEST(stored, event)); older/equal indexed retries are skipped",
          "It locks the entire retrieval.chunks table for 24 hours",
          "It disables the transactional outbox for api_specs"
        ],
        correctIndex: 1,
        explanation: "Per M9-A22 and 0017_retrieval_api_specs_profile.sql, ApiContractsOutboxConsumer retains a durable tombstone row (is_deleted = true) with monotonic acl_version so out-of-order ApiContractIndexedV1 retries at AclVersion <= stored are ignored.",
        refPath: "src/Hemou.Infrastructure/Persistence/Migrations/0017_retrieval_api_specs_profile.sql"
      }
    ]
  }
];

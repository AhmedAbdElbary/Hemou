# M5: Workflows and Approvals

---

## 1. Target

- **Goal and business value:** Enable Hemou to execute multi-step enterprise workflows using Microsoft Agent Framework with persistent pause/resume state, where every write action pauses at a human approval gate showing a clear before/after diff, enforces configurable separation of duties and expiry, executes exactly once via an idempotency key using delegated user authorization, and pushes real-time approval status updates to the Angular UI.
- **User stories covered:**
  - **US-5:** "Raise a change request for spec SP-200 section 4.2." The assistant drafts it, an approver approves, the request is created in the Mock Internal API, and the action is recorded for audit.
- **Release tag:** `v0.6.0`
- **In-scope PRD requirement IDs (primary owner — 5 IDs):**
  - Workflows & approvals: `FR-WF-1`, `FR-WF-2`, `FR-WF-3`, `FR-WF-4`, `FR-WF-5`
- **Explicit extensions of earlier PRD IDs:**
  - `FR-CHAT-1`: adds typed `approval_required` SSE event.
  - `FR-TOOL-1`–`FR-TOOL-4`: activates `Write`-classified tools (e.g., `CreateChangeRequestTool`, `UpdateWorkOrderTool`) against the Mock Internal API with write JWT scopes (`changerequests:write`, `workorders:write`), strictly gated by `ApprovalRequest`.
  - `QA-2`: extends `Hemou.Security.Tests` to prove no write tool ever executes without a valid, non-expired, separation-of-duties-compliant approval, never executes twice, and approval/workflow read surfaces and streams deny both unrelated users and restricted approvers who lack access to the target or involved documents.
- **Explicitly out of scope:**
  - Tamper-evident hash-chained audit log and transactional outbox (M6; M5 emits structured `ApprovalDecisionAudited` / `WriteToolExecuted` events ready for M6 outbox & hash chain)
  - Real external ITSM/EAM connectors such as Jira, SAP PM, or Maximo (PRD Q1; M5 targets the Mock Internal API)
  - Automated email/Teams notifications for approvals or expiring certificates (PRD Q3)

---

## 2. Entry criteria and dependencies

| Dependency | Requirement |
| :--- | :--- |
| Earlier milestones | M4 (`v0.5.0`) merged on `develop`: Keycloak OIDC/JWT, `Approver` and `Engineer` roles, Mock Internal API with write scopes, read-only `Workflow` tool registry, `Hemou.Security.Tests` |
| Workflow engine | Microsoft Agent Framework in `Hemou.Infrastructure` (never referenced by `Hemou.Domain`) supporting checkpointed pause/resume state |
| Real-time transport | **Server-Sent Events** (`GET /api/approvals/stream`, not SignalR — server-to-client push only) authenticated via fetch-based Bearer JWT header (never `EventSource` or query-string tokens), checking authorization on every delivered and replayed event (`FR-WF-5`) |
| AI model | Local Ollama (`llama3.2:3b` or `qwen3.5:4b` for tool/workflow reliability) or optional hosted GitHub Copilot SDK chat adapter (chat only, built-in tools disabled, per-user auth) |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 + DDD rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Database migrations for workflows, approvals, durable execution intent & idempotency | `src/Hemou.Infrastructure/Persistence/Migrations/` | DbUp migrations adding tables: `workflow_runs` (id, conversation_id, requester_principal, involved_document_ids, status, serialized_agent_state JSONB — **never stores bearer or refresh tokens**, created_at, updated_at), `workflow_steps` (workflow_run_id, ordinal, step_name, status, summary_json), `approval_requests` (id, workflow_run_id, tool_name, target_resource, target_version_etag, before_state JSONB, after_state JSONB, final_validated_args JSONB, edited_args JSONB, involved_document_ids, requester_principal, approver_principal, executor_principal, status including `AwaitingReauthorization` and `DispatchPending`, `idempotency_key` unique index, execution_intent_recorded_at, expires_at, decided_at, executed_at, decision_note) | — | Testcontainers migration test verifying unique `idempotency_key` constraint, foreign keys, and version/intent columns | Within budget (2–3 migration files) |
| **C2** | `WorkflowRun` & `ApprovalRequest` aggregates (`FR-WF-1`–`FR-WF-4`) | `src/Hemou.Domain/Workflow/` | Domain aggregates: `WorkflowRun` (`WorkflowStep` child entities, `WorkflowStatus`, `SerializedAgentState`; enforces valid pause/resume/cancel transitions and never persists tokens), `ApprovalRequest` (`ApprovalId`, `IdempotencyKey`, `ActionDiff` before/after bound to final validated tool, target, args, and `TargetVersionETag`, `ApprovalStatus`, `ExpiresAt`, separate `RequesterPrincipal`, `ApproverPrincipal`, and `ExecutorPrincipal`; enforces: **executes at most once**, atomic decision claim, stale-diff / version-mismatch requires regenerated diff and fresh confirmation, `EditAndApprove` regenerates diff and requires confirmation again, expired requests cannot be approved, requester cannot approve own request when separation-of-duties is enabled, rejected requests never execute); domain events (`WorkflowPausedForApproval`, `ApprovalGranted`, `ApprovalReconfirmationRequired`, `ApprovalPausedForReauthorization`, `ApprovalRejected`, `WriteToolExecuted`); repository interfaces (`IWorkflowRunRepository`, `IApprovalRequestRepository`) | — | Domain unit tests covering every `ApprovalRequest` and `WorkflowRun` state transition and invariant (expiry, separation of duties, double-execution rejection, stale target version re-confirmation, `EditAndApprove` re-confirmation, reject-never-executes) | **Flag (>5 files):** two aggregates + VOs + domain events + repository interfaces |
| **C3** | Mock Internal API write endpoints, ETag preconditions & durable idempotency (`FR-TOOL-1`, `FR-WF-3`) | `src/Hemou.MockInternalApi/`, `src/Hemou.Infrastructure/Workflow/` | Mock Internal API endpoints: `POST /api/changerequests` (`changerequests:write` scope), `PATCH /api/workorders/{id}` (`workorders:write` scope, enforces `If-Match` version/ETag precondition returning `412 Precondition Failed` on stale version); durable idempotency store persisted in Postgres/SQLite and committed **together with the mutation**, bound to `(idempotency_key, operation, payload_hash)` (returns original resource on replay, rejects conflicting payload reuse, survives mock restart); Infrastructure write tools: `CreateChangeRequestTool`, `UpdateWorkOrderTool` (fetch current state + version/ETag to compute before/after `ActionDiff`) | `Hemou:Workflows:{ApprovalExpiryMinutes, EnforceSeparationOfDuties, MaxStepsPerRun, MinRemainingTokenLifetimeSeconds}` | API & restart tests verifying write scopes, `If-Match` precondition rejection on stale version, durable idempotency across Mock Internal API restarts, and conflicting payload rejection | Within budget (4–5 prod files) |
| **C4** | Microsoft Agent Framework workflow runner, atomic claim, durable execution intent & startup recovery (`FR-WF-1`, `FR-WF-2`, `FR-WF-3`) | `src/Hemou.Application/Workflow/`, `src/Hemou.Infrastructure/Workflow/` | Application commands/queries: `StartWorkflowCommand`, `DecideApprovalCommand` (recomputes diff from **current** target state at decision time; on `EditAndApprove` or target drift regenerates diff and requires confirmation again; claims decision atomically; verifies **Approver's** fresh token scopes, target authorization, and remaining lifetime; records durable execution intent before HTTP dispatch; executes with `If-Match` version precondition + `IdempotencyKey` using Approver's fresh token, exchanged via RFC 8693 if needed; if token expired or app restarted during dispatch, pauses in `AwaitingReauthorization` and retries the same immutable operation with the same `IdempotencyKey` once reauthorized — never storing bearer or refresh tokens), `ListPendingApprovalsQuery`, `GetApprovalDetailQuery`, `GetWorkflowRunQuery` (Dapper read side — **every read filters strictly by requester ownership OR authorized approver who ALSO has access to target and involved documents**); Infrastructure: `EfWorkflowRunRepository`, `EfApprovalRequestRepository`, `AgentFrameworkWorkflowRunner`, startup recovery scan for `DispatchPending` intents, background expiry sweep | `Hemou:Workflows:ExpirySweepIntervalSeconds` | Testcontainers integration tests: pause/resume across simulated API restart; stale target version shows new diff and requires re-confirmation; `EditAndApprove` regenerates diff and requires re-confirmation; crash before dispatch; crash after remote mutation before local completion; lost HTTP response; concurrent decisions; mock restart; expired token pauses for reauthorization | **Flag (>5 files / >200 lines):** Agent Framework runner + atomic claim/recovery + EF Core repos + Mediator commands/queries |
| **C5** | Chat `approval_required` SSE event & authorized SSE approval stream (`FR-CHAT-1`, `FR-WF-5`) | `src/Hemou.Application/Conversation/`, `src/Hemou.Api/Endpoints/` | `Conversation` triggers workflows via Mediator `StartWorkflowCommand` and emits `approval_required` SSE event (approval ID, action summary, target, version, before/after diff, expiry); API endpoints: `GET /api/approvals`, `GET /api/approvals/{id}`, `POST /api/approvals/{id}/decision` (`RequireApprover` policy + target/document ACL check), `GET /api/approvals/stream` (**SSE only, not SignalR**, fetch-based Bearer auth, re-checks requester/approver + target/document authorization on **every delivered and replayed event**), `GET /api/workflows/{id}` | — | API tests: `approval_required` SSE payload structure; unrelated user denied on list/detail/workflow/stream; restricted approver lacking target/document ACL denied on list/detail/workflow/stream/decision; real-time SSE event delivered only to authorized subscribers | **Flag (>5 files):** chat integration + authorized approval & workflow endpoints + SSE stream |
| **C6** | Angular Approval Cards, Approvals Inbox & live SSE status updates (`FR-WF-2`, `FR-WF-3`, `FR-WF-5`, US-5) | `web/src/app/features/approvals/`, `web/src/app/features/chat/` | `ApprovalCardComponent` (renders inline in chat & inbox: action, target, version, before/after diff viewer, requester, expiry countdown, Approve / Edit & Approve with re-confirmation step / Reject / Reauthorize & Retry buttons for `Approver`), `ApprovalsInboxComponent` (pending & historical approvals), `ApprovalRealtimeService` (fetch-based SSE client with explicit `Authorization` header updating cards without refresh) | — | Angular unit tests + Playwright e2e smoke test for **US-5** (Engineer drafts change request for `SP-200` section 4.2 → Approver edits, re-confirms diff, approves → change request created & reflected live) | **Flag (>5 files / >200 lines):** approval card diff/re-confirm UI + inbox + fetch-SSE subscription |
| **C7** | Write-tool & read-surface security tests (`QA-2`), ADR & docs | `tests/Hemou.Security.Tests/`, `docs/`, `README.md` | Security tests proving: write tool NEVER executes without approval; self-approval blocked when separation-of-duties enabled; expired/rejected approval never executes; double-submit/crash/lost-response executes once; unrelated user AND restricted approver cannot view approval list/detail/workflow/SSE events; ADR `0009-agent-framework-workflows-and-approval-gates.md`; updated `docs/security.md`, `docs/configuration.md`, `README.md` with US-5 GIF/screenshots | — | `Hemou.Security.Tests` + `Hemou.Architecture.Tests` green in CI | Within budget (docs + tests) |

---

## 4. Domain design

| Aspect | M5 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `Workflow` (full aggregates + write tools + real-time status), `Conversation` (`approval_required` SSE event + Mediator command dispatch to `Workflow`) |
| **Aggregates & invariants** | **`WorkflowRun`** (`Workflow`): owns `WorkflowStep` entities and checkpointed `SerializedAgentState` (never persists bearer or refresh tokens); cannot resume a `Completed`, `Failed`, or `Cancelled` run; automatically enters `WaitingForApproval` on any `Write`-classified tool.<br/>**`ApprovalRequest`** (`Workflow`): binds `IdempotencyKey`, `ActionDiff`, final validated tool/target/args, `TargetVersionETag`, `ExpiresAt`, and separate `RequesterPrincipal`, `ApproverPrincipal`, and `ExecutorPrincipal`; **executes at most once** via atomic claim + durable execution intent (`Pending -> DispatchPending -> Executed` or `AwaitingReauthorization -> Executed`); recomputes diff at decision time and requires fresh confirmation on `EditAndApprove` or target version drift; cannot approve after `ExpiresAt`; cannot approve when `ApproverPrincipal == RequesterPrincipal` and `EnforceSeparationOfDuties` is true; `Rejected` or `Expired` requests never execute. |
| **Value objects** | `WorkflowRunId`, `WorkflowStatus`, `SerializedAgentState`, `ApprovalId`, `IdempotencyKey`, `ActionDiff` (before/after), `ApprovalStatus`. |
| **Domain & integration events** | Domain events: `WorkflowPausedForApproval`, `ApprovalGranted`, `ApprovalRejected`, `WriteToolExecuted`. Integration events: `ApprovalDecisionAudited` (`Workflow -> Audit` in M6), `ApprovalStatusChanged` (UI real-time push). |
| **Commands / Queries (Mediator)** | Commands: `StartWorkflowCommand`, `DecideApprovalCommand`. Queries (Dapper read side): `ListPendingApprovalsQuery`, `GetWorkflowRunQuery`. |
| **Repositories (EF Core write)** | `IWorkflowRunRepository`, `IApprovalRequestRepository`. |
| **Context boundary rules** | `Conversation` never creates or mutates `WorkflowRun` or `ApprovalRequest` directly—it dispatches `StartWorkflowCommand` via Mediator. `Workflow` never reads `Conversation` or `Knowledge` tables directly (fetches any needed context via application contracts). Enforced by `Hemou.Architecture.Tests`. |

---

## 5. Workflow

### (a) M5 Runtime Flow

```mermaid
sequenceDiagram
    actor Engineer
    actor Approver
    participant UI as Angular Chat & Approvals UI
    participant API as Hemou.Api
    participant WF as Workflow Context (Agent Framework)
    participant DB as Postgres (WorkflowRun + ApprovalRequest)
    participant MOCK as Mock Internal API

    Engineer->>UI: "Raise a change request for spec SP-200 section 4.2"
    UI->>API: POST /api/chat/stream (Bearer JWT)
    API->>WF: StartWorkflowCommand
    WF->>WF: Draft payload + compute before/after ActionDiff
    WF->>DB: Persist paused WorkflowRun + Pending ApprovalRequest (IdempotencyKey)
    WF-->>API: approval_required SSE event
    API-->>UI: Render Approval Card (before/after diff, expiry)

    Approver->>UI: Review diff & click Approve (or Edit & Approve -> re-confirm / Reject)
    UI->>API: POST /api/approvals/{id}/decision (Approver fresh JWT)
    API->>WF: DecideApprovalCommand (recompute diff from current state, check role/ACL/expiry/SoD)
    WF->>DB: Atomic claim + durable execution intent (DispatchPending)
    WF->>MOCK: POST /api/changerequests (Idempotency-Key + If-Match ETag + Approver fresh JWT)
    MOCK-->>WF: 201 Created (CR-1042, committed with durable idempotency record)
    WF->>DB: Mark ApprovalRequest Executed + WorkflowRun Completed
    WF-->>UI: Real-time ApprovalStatusChanged event (SSE, auth checked per event)
```

### (b) Delivery Workflow

```mermaid
flowchart LR
    T[Teacher explains concepts] --> L[Learner hands M5 spec to Implementing Agent]
    L --> B[Agent works on feature/m5-workflows-approvals]
    B --> R[Review session]
    R --> F[Fixes applied]
    F --> PR[PR to develop]
    PR --> TAG[Release tag v0.6.0]
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Learns durable agent pause/resume, human-in-the-loop approval gates, separation of duties, and idempotency keys; drives C1–C7 and demos US-5 |
| **Teacher / Coordinator** | Explains delegated authorization across async approval boundaries and idempotent retries; audits M5 deliverables |
| **Implementing agent** | Implements C1–C7 on `feature/m5-workflows-approvals` with domain, security, and Playwright e2e tests |
| **Reviewer** | Audits zero unapproved writes, separation-of-duties enforcement, exactly-once execution, schema re-validation on `EditAndApprove`, and delegated token handling |

---

## 6. Acceptance criteria

| AC ID | Given / When / Then | PRD IDs | Verification |
| :--- | :--- | :--- | :--- |
| **AC-M5-1** | **Given** a multi-step workflow triggered by **US-5** ("Raise a change request for spec SP-200 section 4.2"), **When** the agent proposes a write tool call and the API restarts before approval, **Then** `WorkflowRun` persists its serialized Agent Framework state in Postgres, pauses in `WaitingForApproval`, and resumes cleanly after restart once approved. | `FR-WF-1` | Integration (Testcontainers) |
| **AC-M5-2** | **Given** any `Write`-classified tool invocation, **When** reached during a workflow, **Then** execution pauses before calling the Mock Internal API, emits an `approval_required` SSE event, and displays an Approval Card showing action, target, before/after diff, requester, and expiry. | `FR-WF-2` (US-5) | API, Angular unit, e2e (Playwright) |
| **AC-M5-3** | **Given** a pending `ApprovalRequest` bound to final validated tool, target, args, and target version/ETag, **When** (a) an `Approver` chooses `Approve`, `EditAndApprove`, or `Reject`, (b) the target changes before decision or execution (`If-Match` precondition mismatch), (c) crashes occur before dispatch, after remote mutation before local completion, on lost HTTP response, under concurrent decisions, or across Mock Internal API restart, or (d) the Approver's token is expired/restarted, **Then** `Reject` never calls the API; `EditAndApprove` and target drift regenerate the diff and require confirmation again (never overwriting silently); durable execution intent + startup recovery scan + Mock Internal API's durable idempotency record guarantee **exactly-once** execution; expired tokens pause for reauthorization and retry the same immutable operation with the same `IdempotencyKey` (zero bearer/refresh tokens stored in checkpoints); and expired requests cannot be approved. | `FR-WF-3`, `QA-2` | Domain unit, integration (Testcontainers + crash/restart), API |
| **AC-M5-4** | **Given** `Hemou:Workflows:EnforceSeparationOfDuties` is `true`, **When** the requesting user (even if they hold the `Approver` role) attempts to approve their own `ApprovalRequest`, **Then** `ApprovalRequest` rejects the decision with HTTP `403` ProblemDetails and does not execute the write tool. | `FR-WF-4`, `QA-2` | Domain unit, API (security) |
| **AC-M5-5** | **Given** an Engineer viewing the chat, an authorized Approver viewing the Approvals Inbox, an unrelated user, and a restricted Approver who lacks ACL access to the target or involved documents, **When** approval list, approval detail, workflow status, or SSE live/replayed events (`GET /api/approvals/stream`) are requested or pushed, **Then** authorized users receive real-time SSE updates without page reload, while unrelated users and restricted approvers are denied access to snapshots, diffs, arguments, and streamed/replayed events. | `FR-WF-5`, `QA-2` (US-5) | API (security), Angular unit, e2e (Playwright), demo |
| **AC-M5-6** | **Given** a write tool call attempted directly without a matching `Approved` `ApprovalRequest` (or with an already-`Executed` request), **When** submitted to the Workflow handler, **Then** the call is blocked (`QA-2`) and `Hemou.Architecture.Tests` confirms zero layer or cross-context violations. | `QA-2`, `NFR-MAINT-1` | Security tests, architecture tests |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Executing a write tool inline before persisting `ApprovalRequest` | Unapproved mutation on internal systems | Enforce hard gate in `Workflow` Application layer: `Write` tools can ONLY run via an `Approved` `ApprovalRequest` transition |
| Storing a user's raw short-lived JWT in Postgres to replay hours later on approval | Credential exposure at rest and token expiry failures | Never persist raw access tokens in Postgres; execute with the approving user's delegated JWT (or configured OBO exchange) and record both `requester_principal` and `approver_principal` |
| Skipping JSON schema validation on `EditAndApprove` | Approver edits or tampered payloads bypass tool input validation | Re-run full JSON schema validation on `edited_args` before transitioning to `Approved` |
| Missing database uniqueness on `idempotency_key` | Race condition on double-click creates duplicate change requests | Enforce unique index on `approval_requests.idempotency_key` + optimistic concurrency + `Idempotency-Key` header on Mock Internal API |
| Allowing LLM prompt injection in a spec document to auto-approve a write action | Unauthorized enterprise state change | Only human `Approver` JWT requests to `POST /api/approvals/{id}/decision` can approve; LLM has zero access to approval decision commands |

---

## 8. Demo script and portfolio artifacts

- **Demo script (US-5):**
  1. Sign in as **Engineer** → ask "Raise a change request for spec SP-200 section 4.2."
  2. Watch Hemou cite clause 4.2 of `SP-200`, draft the change request, pause the workflow, and stream an inline Approval Card showing target, before/after diff, and expiry.
  3. Attempt to approve as the same user (with separation of duties enabled) → show clean denial.
  4. Sign in as **Approver** in a second browser window → open Approvals Inbox → edit a field and click **Edit & Approve**.
  5. Watch the Engineer's chat card update live to `Executed` with the created Change Request ID from the Mock Internal API.
- **Portfolio artifacts:**
  - Animated GIF / screenshots of US-5 Approval Card (before/after diff) and live status update.
  - Updated `README.md`, `docs/security.md`, `docs/configuration.md`, `docs/adr/0009-agent-framework-workflows-and-approval-gates.md`.

---

## 9. Risks and open questions

- **Resolved design decisions:**
  - **Execution token on approval:** The write executes with the **Approver's** fresh token at approval time (exchanged via RFC 8693 if needed). `RequesterPrincipal`, `ApproverPrincipal`, and `ExecutorPrincipal` are recorded separately, and scopes, target authorization, and remaining token lifetime are verified before dispatch. If the token has expired or the app restarted, execution pauses in `AwaitingReauthorization` and retries the same immutable operation with the same `IdempotencyKey` once reauthorized. Never store bearer tokens in checkpoints and never store refresh tokens in M5.
  - **Real-time transport (`FR-WF-5`):** **SSE only** (`GET /api/approvals/stream`, not SignalR), because updates are strictly server-to-client. Authorization is checked on every delivered and replayed event.
- **External real-world write connectors:** Remain out of scope for v1 (Mock Internal API proves the full approval/idempotency/ETag pattern).

---

## 10. Effort estimate

- **Estimated effort:** 24–32 hours (~3–4 weeks at 6–10 hours/week).
- **Expected file count:** ~32–42 production files (`Workflow` aggregates/runner/repos, Mock Internal API write endpoints, Angular approval cards & inbox) and ~18–24 test files (including Playwright US-5 smoke test & `Hemou.Security.Tests`).

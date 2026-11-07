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
  - `QA-2`: extends `Hemou.Security.Tests` to prove no write tool ever executes without a valid, non-expired, separation-of-duties-compliant approval, and never executes twice.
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
| Real-time transport | Server-Sent Events (`GET /api/approvals/stream`) or SignalR hub authenticated via JWT for live approval status updates (`FR-WF-5`) |
| AI model | Local Ollama (`llama3.2:3b` or `qwen3.5:4b` for tool/workflow reliability) or optional hosted GitHub Copilot SDK chat adapter (chat only, built-in tools disabled, per-user auth) |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 + DDD rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Database migrations for workflows, approvals & idempotency | `src/Hemou.Infrastructure/Persistence/Migrations/` | DbUp migrations adding tables: `workflow_runs` (id, conversation_id, requester_principal, status, serialized_agent_state JSONB, created_at, updated_at), `workflow_steps` (workflow_run_id, ordinal, step_name, status, summary_json), `approval_requests` (id, workflow_run_id, tool_name, target_resource, before_state JSONB, after_state JSONB, proposed_args JSONB, edited_args JSONB, requester_principal, approver_principal, status, `idempotency_key` unique index, expires_at, decided_at, executed_at, decision_note) | — | Testcontainers migration test verifying unique `idempotency_key` constraint and foreign keys | Within budget (2–3 migration files) |
| **C2** | `WorkflowRun` & `ApprovalRequest` aggregates (`FR-WF-1`–`FR-WF-4`) | `src/Hemou.Domain/Workflow/` | Domain aggregates: `WorkflowRun` (`WorkflowStep` child entities, `WorkflowStatus`, `SerializedAgentState`; enforces valid pause/resume/cancel transitions), `ApprovalRequest` (`ApprovalId`, `IdempotencyKey`, `ActionDiff` before/after, `ApprovalStatus`, `ExpiresAt`; enforces: **executes at most once**, expired requests cannot be approved, requester cannot approve own request when separation-of-duties is enabled, rejected requests never execute); domain events (`WorkflowPausedForApproval`, `ApprovalGranted`, `ApprovalRejected`, `WriteToolExecuted`); repository interfaces (`IWorkflowRunRepository`, `IApprovalRequestRepository`) | — | Domain unit tests covering every `ApprovalRequest` and `WorkflowRun` state transition and invariant (expiry, separation of duties, double-execution rejection, reject-never-executes) | **Flag (>5 files):** two aggregates + VOs + domain events + repository interfaces |
| **C3** | Mock Internal API write endpoints & idempotency support (`FR-TOOL-1`, `FR-WF-3`) | `src/Hemou.MockInternalApi/`, `src/Hemou.Infrastructure/Workflow/` | Mock Internal API endpoints: `POST /api/changerequests` (`changerequests:write` scope, honors `Idempotency-Key` header returning original resource on replay), `PATCH /api/workorders/{id}` (`workorders:write` scope, honors `Idempotency-Key`); Infrastructure write tools: `CreateChangeRequestTool`, `UpdateWorkOrderTool` (fetch current state to compute before/after `ActionDiff` prior to pausing for approval) | `Hemou:Workflows:{ApprovalExpiryMinutes, EnforceSeparationOfDuties, MaxStepsPerRun}` | API tests verifying write scopes enforced by Mock Internal API and duplicate `Idempotency-Key` returns single created resource without duplicating state | Within budget (4–5 prod files) |
| **C4** | Microsoft Agent Framework workflow runner, EF Core repositories & Mediator commands (`FR-WF-1`, `FR-WF-2`, `FR-WF-3`) | `src/Hemou.Application/Workflow/`, `src/Hemou.Infrastructure/Workflow/` | Application commands/queries: `StartWorkflowCommand`, `DecideApprovalCommand` (`Approve`, `EditAndApprove` with JSON-schema re-validation of edited args, `Reject`), `ListPendingApprovalsQuery`, `GetWorkflowRunQuery` (Dapper read side); Infrastructure: `EfWorkflowRunRepository`, `EfApprovalRequestRepository`, `AgentFrameworkWorkflowRunner` (executes multi-step workflow, persists checkpointed state and pauses immediately on any `Write` tool by creating an `ApprovalRequest`, resumes execution on approval with `IdempotencyKey` and delegated user authorization); background expiry sweep marking overdue pending approvals `Expired` | `Hemou:Workflows:ExpirySweepIntervalSeconds` | Testcontainers integration tests: pause/resume across simulated API restart, `EditAndApprove` validates edited args against tool schema, replay of approval decision executes write tool **exactly once**, expired approval rejected | **Flag (>5 files / >200 lines):** Agent Framework runner + EF Core repos + Mediator commands/queries |
| **C5** | Chat `approval_required` SSE event & real-time approval status APIs (`FR-CHAT-1`, `FR-WF-5`) | `src/Hemou.Application/Conversation/`, `src/Hemou.Api/Endpoints/` | `Conversation` triggers workflows via Mediator `StartWorkflowCommand` and emits `approval_required` SSE event (approval ID, action summary, target, before/after diff, expiry); API endpoints: `GET /api/approvals` (`Approver`/`Admin` or requester's own), `GET /api/approvals/{id}`, `POST /api/approvals/{id}/decision` (`RequireApprover` policy), `GET /api/approvals/stream` (authenticated SSE/SignalR channel pushing `ApprovalStatusChanged` in real time), `GET /api/workflows/{id}` | — | API tests: `approval_required` SSE payload structure, non-`Approver` gets 403 on decision endpoint, real-time status event delivered on decision | **Flag (>5 files):** chat integration + approval & workflow endpoints + real-time push |
| **C6** | Angular Approval Cards, Approvals Inbox & live status updates (`FR-WF-2`, `FR-WF-3`, `FR-WF-5`, US-5) | `web/src/app/features/approvals/`, `web/src/app/features/chat/` | `ApprovalCardComponent` (renders inline in chat & inbox: action, target, before/after diff viewer, requester, expiry countdown, Approve / Edit & Approve / Reject buttons for `Approver`), `ApprovalsInboxComponent` (pending & historical approvals), `ApprovalRealtimeService` (subscribes to live status stream and updates cards without refresh) | — | Angular unit tests + Playwright e2e smoke test for **US-5** (Engineer drafts change request for `SP-200` section 4.2 → Approver approves → change request created & reflected live) | **Flag (>5 files / >200 lines):** approval card diff UI + inbox + real-time subscription |
| **C7** | Write-tool security tests (`QA-2`), ADR & docs | `tests/Hemou.Security.Tests/`, `docs/`, `README.md` | Security tests proving: write tool NEVER executes without approval, self-approval blocked when separation-of-duties enabled, expired/rejected approval never executes, double-submit executes once; ADR `0009-agent-framework-workflows-and-approval-gates.md`; updated `docs/security.md`, `docs/configuration.md`, `README.md` with US-5 GIF/screenshots | — | `Hemou.Security.Tests` + `Hemou.Architecture.Tests` green in CI | Within budget (docs + tests) |

---

## 4. Domain design

| Aspect | M5 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `Workflow` (full aggregates + write tools + real-time status), `Conversation` (`approval_required` SSE event + Mediator command dispatch to `Workflow`) |
| **Aggregates & invariants** | **`WorkflowRun`** (`Workflow`): owns `WorkflowStep` entities and checkpointed `SerializedAgentState`; cannot resume a `Completed`, `Failed`, or `Cancelled` run; automatically enters `WaitingForApproval` on any `Write`-classified tool.<br/>**`ApprovalRequest`** (`Workflow`): owns `IdempotencyKey`, `ActionDiff`, `ExpiresAt`, `RequesterPrincipal`, `ApproverPrincipal`; **executes at most once** (`Pending -> Approved -> Executed`); cannot approve after `ExpiresAt`; cannot approve when `ApproverPrincipal == RequesterPrincipal` and `EnforceSeparationOfDuties` is true; `Rejected` or `Expired` requests never execute. |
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

    Approver->>UI: Review diff & click Approve (or Edit & Approve / Reject)
    UI->>API: POST /api/approvals/{id}/decision (Approver JWT)
    API->>WF: DecideApprovalCommand (check role, expiry, separation of duties)
    WF->>DB: Transition ApprovalRequest -> Approved
    WF->>MOCK: POST /api/changerequests (Idempotency-Key + delegated JWT)
    MOCK-->>WF: 201 Created (CR-1042)
    WF->>DB: Mark ApprovalRequest Executed + WorkflowRun Completed
    WF-->>UI: Real-time ApprovalStatusChanged event (SSE/SignalR)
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
| **AC-M5-3** | **Given** a pending `ApprovalRequest`, **When** an `Approver` chooses `Approve`, `EditAndApprove` (with schema-valid changes), or `Reject`, **Then** `Reject` terminates without calling the internal API, `EditAndApprove` validates edited arguments before execution, `Approve`/`EditAndApprove` executes the write tool **exactly once** via `IdempotencyKey` (even under concurrent double-clicks/retries), and an expired request cannot be approved. | `FR-WF-3`, `QA-2` | Domain unit, integration (Testcontainers), API |
| **AC-M5-4** | **Given** `Hemou:Workflows:EnforceSeparationOfDuties` is `true`, **When** the requesting user (even if they hold the `Approver` role) attempts to approve their own `ApprovalRequest`, **Then** `ApprovalRequest` rejects the decision with HTTP `403` ProblemDetails and does not execute the write tool. | `FR-WF-4`, `QA-2` | Domain unit, API (security) |
| **AC-M5-5** | **Given** an Engineer viewing the chat and an Approver viewing the Approvals Inbox, **When** the Approver approves or rejects a request, **Then** both views receive the updated status in real time via SSE/SignalR without a manual page reload. | `FR-WF-5` (US-5) | API, Angular unit, e2e (Playwright), demo |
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

- **Delegated identity on async approval execution:** When an Engineer requests a change and an Approver approves it 30 minutes later, the Engineer's original access token has typically expired and must never be stored in the database. *Open question:* Should the write call to Mock Internal API use the **Approver's** delegated JWT (recording the Engineer as `requestedBy` in payload/audit), or an RFC 8693 token exchange? Default to Approver's JWT + explicit `requestedBy` metadata unless OBO is required.
- **SSE vs SignalR for `FR-WF-5`:** Hemou already uses SSE for chat streaming; adding an authenticated SSE endpoint (`GET /api/approvals/stream`) avoids introducing a second real-time protocol unless bidirectional messaging is needed. Confirm SSE vs SignalR before implementation.

---

## 10. Effort estimate

- **Estimated effort:** 24–32 hours (~3–4 weeks at 6–10 hours/week).
- **Expected file count:** ~32–42 production files (`Workflow` aggregates/runner/repos, Mock Internal API write endpoints, Angular approval cards & inbox) and ~18–24 test files (including Playwright US-5 smoke test & `Hemou.Security.Tests`).

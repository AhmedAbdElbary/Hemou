# M5 Prep Digest — Workflows & Approvals (`v0.6.0`)

**Spec:** `docs/milestones/M005-workflows-approvals.md` | **Domain Model:** `docs/domain-model.md`
**Branch:** `feature/m5-workflows-approvals` (branched from verified M4 HEAD)
**Primary PRD IDs (5):** `FR-WF-1`..`FR-WF-5`
**Extensions:** `FR-CHAT-1` (`approval_required`), `FR-TOOL-1`..`4` (write tools), `QA-2` (write approval & read-surface security tests)
**User Stories:** **US-5** ("Raise a change request for spec SP-200 section 4.2" → draft → approve → execute → audit)
**Audit Depth:** **Deep** (security + crash-recovery critical milestone)

---

## 1. Recommended 3-Phase Split (≤4 Opus Turns)

| Phase | Spec Commits | Scope & Core Deliverables | Key Gate Checks |
| :---: | :---: | :--- | :--- |
| **Phase A** | **C1, C2, C3** | DbUp migration for `workflow.workflow_runs`, `workflow_steps`, `approval_requests` (unique `idempotency_key`, `target_version_etag`, `execution_intent_recorded_at`, `AwaitingReauthorization`/`DispatchPending` statuses, separate requester/approver/executor principals, NEVER stores bearer/refresh tokens); Domain aggregates `WorkflowRun` & `ApprovalRequest` (enforces execute-at-most-once, atomic claim, stale diff/version re-confirmation, `EditAndApprove` re-confirmation, expiry, configurable separation of duties, reject-never-executes); Mock Internal API write endpoints (`POST /api/changerequests`, `PATCH /api/workorders/{id}` with `If-Match` ETag → `412` on stale version + durable idempotency store committed atomically with mutation, bound to `(idempotency_key, operation, payload_hash)`); `CreateChangeRequestTool`, `UpdateWorkOrderTool` | `dotnet build -warnaserror`, `Hemou.Architecture.Tests`, Domain invariant unit tests, Mock API ETag `412` + restart-durable idempotency tests |
| **Phase B** | **C4, C5** | Microsoft Agent Framework `AgentFrameworkWorkflowRunner` (checkpointed pause/resume, zero token persistence), `StartWorkflowCommand`, `DecideApprovalCommand` (recomputes diff from **current** state; regenerates diff & requires re-confirmation on `EditAndApprove` or target drift; claims decision atomically; uses **Approver's fresh token** [exchanged if needed] verifying scopes, target authz, and remaining lifetime; records durable execution intent before HTTP dispatch; on expiry/restart pauses in `AwaitingReauthorization` and retries same immutable operation with same `IdempotencyKey`), startup recovery scan for `DispatchPending`, expiry sweep; authorized Dapper queries & **SSE-only** `/api/approvals/stream` (NOT SignalR; fetch-based Bearer header; checks requester ownership OR authorized approver WITH target/document ACL on every list/detail/workflow/delivered/replayed event); `approval_required` SSE event in Chat | Full `dotnet test`, Testcontainers crash-before-dispatch / crash-after-remote-mutation / lost-response / concurrent-decision / mock-restart / expired-token tests, `QA-2` security tests (unrelated user + restricted approver denied on list/detail/workflow/stream/decision) |
| **Phase C** | **C6, C7 + assumptions** | Angular Approval Cards (before/after diff, `Approve` / `Edit & Approve` with diff re-confirmation / `Reject`, reauthorization banner, live SSE approval stream with explicit Bearer `fetch()`), Workflows status view; Playwright e2e smoke test for **US-5**; ADR, `docs/configuration.md`, `README.md`, `docs/assumptions-and-decisions.md` | `ng lint/test/build`, Playwright US-5 e2e smoke test |

---

## 2. Critical Pitfalls & Non-Negotiables (Opus Risk Checklist)

1. **Approver's fresh token executes writes:** Record `RequesterPrincipal`, `ApproverPrincipal`, and `ExecutorPrincipal` separately; NEVER store bearer or refresh tokens in workflow checkpoints; pause in `AwaitingReauthorization` if token expired or app restarted.
2. **Fresh diff + ETag precondition:** Always recompute diff from current target state at decision time; `EditAndApprove` or target drift regenerates diff and forces renewed confirmation; downstream executes with `If-Match` ETag (`412` on drift).
3. **Exactly-once crash recovery:** Atomic decision claim → durable `DispatchPending` execution intent → Mock API durable idempotency store committed atomically with mutation → startup recovery scan.
4. **Read-surface authorization:** Approval list/detail/workflow/SSE stream (including replayed events) enforce requester ownership OR authorized approver WITH target/document ACLs.
5. **SSE only (not SignalR):** Fetch-based Bearer auth, zero query-string tokens.

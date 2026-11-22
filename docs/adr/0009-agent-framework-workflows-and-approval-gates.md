# ADR 0009: Agent Framework Workflows, Human Approval Gates, and Crash-Safe Execution

- **Status:** Accepted (Milestone M5, `v0.6.0`)
- **Context:** Milestone M4 enabled read-only enterprise tool calls with user-delegated JWT forwarding. M5 introduces `Write`-classified tools (`create_change_request`, `update_work_order`) for multi-step workflows (US-5). Write actions must never execute without explicit human approval, must enforce configurable separation of duties and expiry, must execute at most once across crashes/restarts/lost responses, and must never persist bearer or refresh tokens.

## Decision

1. **Domain-First State Machine & Hard Write Gate (`Hemou.Domain.Workflow`):**
   - `WorkflowRun` (`Running`, `WaitingForApproval`, `Completed`, `Failed`, `Cancelled`) owns `WorkflowStep` entities and `SerializedAgentState` (enforcing a recursive JSON property-name denylist and JWT-pattern rejection so tokens can never be persisted).
   - `ApprovalRequest` (`Pending`, `ReconfirmationRequired`, `DispatchPending`, `AwaitingReauthorization`, `Executed`, `Rejected`, `Expired`, `Failed`) binds `IdempotencyKey`, `ActionDiff` (before/after + `TargetVersionETag`), `PayloadHash`, `ExpiresAtUtc`, and separate `RequesterPrincipal`, `ApproverPrincipal`, and `ExecutorPrincipal`.
   - `IWriteToolExecutor` enforces in code that only an `ApprovalRequest` in `DispatchPending` can dispatch to `MockInternalApi`. `Reject` and `Expired` are terminal for execution.
2. **Microsoft Agent Framework (`1.28.0`, MIT) Behind `IWorkflowRunner`:**
   - `Microsoft.Agents.AI.Workflows` (`1.28.0`) is referenced only by `Hemou.Infrastructure`, behind `Hemou.Application.Workflow.IWorkflowRunner`.
   - `AgentFrameworkWorkflowRunner` builds a 2-executor + `RequestPort` graph (`DraftStepExecutor` → `RequestPort("approval")` → `CompleteStepExecutor`), runs `InProcessExecution.RunStreamingAsync` until `RequestInfoEvent` + `SuperStepCompletedEvent`, and persists the AF JSON checkpoint store into `workflow.workflow_runs.serialized_agent_state`. On approval, `ResumeAndCompleteAsync` restores the checkpoint into a fresh workflow instance via `InProcessExecution.ResumeStreamingAsync`, delivers the execution result via `SendResponseAsync(ExternalResponse)`, and runs `CompleteStepExecutor` to completion.
3. **Atomic Claim, Durable Intent, and Crash Recovery:**
   - `DecideApprovalHandler` re-checks `Approver` role, tool write scope, `IDocumentAclChecker` on all `InvolvedDocumentIds`, `ExpectedRowVersion` + `ExpectedPayloadHash` (`409 workflow.stale_confirmation`), `MinRemainingTokenLifetimeSeconds` (on both incoming and resolved/exchanged tokens), Separation of Duties (`EnforceSeparationOfDuties`), and live target ETag drift (`ReconfirmationRequired`).
   - `EditAndApprove` rejects target-resource retargeting (`400 workflow.target_change_forbidden`), re-validates schema, regenerates `ActionDiff` + canonical `PayloadHash` (`PayloadHasher`), and requires explicit `Confirm` in a separate call.
   - `EfApprovalRequestRepository.TryClaimAsync` atomically transitions `Pending | ReconfirmationRequired | AwaitingReauthorization -> DispatchPending` with `row_version` concurrency (`409` on race) **before** HTTP dispatch. `DispatchAttemptedAtUtc` prevents first dispatch after `ExpiresAtUtc` while allowing outcome reconciliation.
   - HTTP dispatch uses `CancellationToken.None` (decoupled from `RequestAborted`); timeouts (`workflow.timeout`), `401`, and transport failures transition to `AwaitingReauthorization` (never `Failed` for unknown outcomes). `ApprovalRequest` `Executed` and `WorkflowRun` `Completed` commit in one `IUnitOfWork` transaction, and `WorkflowStartupRecoveryHostedService` recovers both `DispatchPending` approvals and any `Executed` approvals with stranded runs.
   - `Hemou.MockInternalApi` persists mutations and `(idempotency_key, operation, payload_hash)` (with `requestedBy` frozen at draft time) in a single `Microsoft.Data.Sqlite` transaction, enforces `If-Match` (`428` missing, `412` stale), replays identical requests, and returns `422` on conflicting payload reuse.
4. **Authorized Read Surfaces, Audit Emissions & SSE Stream (`GET /api/approvals/stream`):**
   - `StartWorkflowHandler`, `DecideApprovalHandler`, and `ReauthorizeApprovalHandler` explicitly publish `DomainEventNotification`s and redacted `ApprovalDecisionAudited` notifications via `IPublisher` after persistence.
   - Dapper read queries (`ListApprovalsQuery`, `GetApprovalDetailQuery`, `GetWorkflowRunQuery`) filter by `requester_principal = caller` OR (`Approver` ∧ tool write scope ∧ `IDocumentAclChecker` on all `involved_document_ids`), returning `200` filtered list and `404` on unauthorized detail to prevent existence leaks.
   - `GET /api/approvals/stream` uses `fetch()` + `ReadableStream` with `Authorization: Bearer` header only (rejecting `access_token` query parameters with `401`), terminates at the caller's JWT `exp`, supports `Last-Event-ID` replay from an in-process bounded buffer, and re-evaluates authorization **per event** at both live delivery and replay.

## Consequences

- Zero unapproved writes, zero double-executions, and zero persisted bearer/refresh tokens.
- Single-instance in-process SSE replay buffer is a documented gap (`M5-A6`), deferred to multi-instance `LISTEN/NOTIFY` in M11.
- Outbox and tamper-evident hash-chaining of `ApprovalDecisionAudited` / `WriteToolExecuted` events arrive in M6.

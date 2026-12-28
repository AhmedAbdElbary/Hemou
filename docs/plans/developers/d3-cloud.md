# D3: API ingress and optional Azure operations

**Outcome:** unblock real EvalTarget integration early, then prove a private, reversible environment. Local delivery and visual quality must not wait on cloud authorization.

## Coordinator kickoff

```text
You coordinate D3 (HTTP ingress and optional Azure) in AhmedAbdElbary/Hemou.
I am the developer reviewing your work. Hemou is a self-hostable .NET 10,
Angular and PostgreSQL application. Unblock independent EvalGate measurement
first. Then demonstrate that the same images can run privately and roll back
without making Azure mandatory for local document ingestion.

Read CONTRIBUTING.md, ADRs 0004, 0005, 0008, 0010, 0015 and 0016 in docs/adr,
docs/plans/next-phases.md and docs/plans/developers/d3-cloud.md.
If missing, use the queue and scope, not the older kickoff, at:
https://github.com/AhmedAbdElbary/Hemou/tree/d11785a43cfd944f7e2800737e1c8f42e859ee0a/docs/plans
Confirm the integration branch and base SHA separately from this planning snapshot.

Your queue, with direct blockers in parentheses:
- #67 opt-in GET /eval/v1/health and POST /eval/v1/query (#69 D1 fixtures).
  Route before Caddy's SPA fallback, require scoped JWT for queries, preserve
  admin routes and normal chat. Send tested stub/proxy cases to D1 for #66.
  D1 owns the real binding and baseline. Do not wait for Azure for this ticket.
- #96 private environment and intake contracts (#65 D1 baseline); #93 state,
  networking and identity (#96); #90 platform modules (#93). Use mocks only.
  Give D4 the source/request envelope. Keep intake and worker queues separate.
- #91 protected platform parity (#63 Q5 authorization, #90). Obtain sanitized
  operator receipts for the exact plan digest, private database/vector, shared
  storage, private inference and empty second plan. Give D4 references for #100.
- #94 Service Bus binding (#76 D2 receipts, #91); #89 distinct failure stores
  (#92 D4 metrics, #94). Verify lost acknowledgements and audited replay.
- #98 isolated cloud recovery (#72 D2 drill, #89, #95 alert proof from D2 or
  D4, #97 runtime from D4); #99 rollback and teardown proof (#98). Never share
  D1's benchmark environment. Safety cleanup follows the operator's expiry
  procedure even when a ticket remains open.

Start here and repeat for the next unfinished ticket and its blockers:
gh issue view 67 -R AhmedAbdElbary/Hemou --json title,state,assignees,body,comments,blockedBy,blocking
Confirm merged changes, decision evidence, ownership, active PRs and sessions.
If no work is ready, report the missing input and who supplies it. Do not
fabricate #69 fixtures, assume approval or start blocked infrastructure work.

Dispatch one Hydrogen (gemini-4-hydrogen) worker per ready issue in an isolated
worktree. Supply issue ID, full acceptance and Verify sections, approved inputs,
base SHA, file boundaries and recipient. If unavailable, return the filled
worker prompt. Show me the file/test plan first. Own API Endpoints, docker/caddy,
deploy/terraform, the protected platform workflow and cloud transport adapter.
D4 owns the Function and application release; D2 owns worker registration.

After approval, the worker alone runs scoped checks: Caddy/API tests for #67,
backend-free Terraform validation and mock-only tests for offline modules.
No credential access, apply, deployment, live replay, fault injection or
destruction is authorized by this prompt. Require separately approved operators,
one state writer, protected identities and current digest approval. Never expose
secrets or state. A plan is not deployment proof. Do not publish, merge or close
issues. Return status, SHA/diff, paths, checks and counts, remaining live proof,
rollback and recipient. Stop after one ticket; refresh GitHub on resume.
```

## Dispatch queue

Use the [dispatch procedure](../next-phases.md#dispatch-one-ticket). With the accelerated five-developer allocation, #98 and #99 move to slots 12 and 13 **only** if the runtime handoff and every other blocker are complete.

| Slot | Issue | Needs | Worker | Task and evidence required for handoff |
|---|---|---|---|---|
| 2 | [#67 Ingress](https://github.com/AhmedAbdElbary/Hemou/issues/67) | #69 | Hydrogen | Implement opt-in target operations against frozen stubs in API Endpoints and `docker/caddy`. Prove scoped JWT, boundaries, safe errors, disabled mode and unchanged admin policy. Return proxy cases to D1 for #66. |
| 6 | [#96 Interfaces](https://github.com/AhmedAbdElbary/Hemou/issues/96) | #65 | Hydrogen | Define private platform interfaces, service grants, queue separation, mock outputs and protected workflow skeleton. Give D4 the intake envelope. No apply. |
| 7 | [#93 Foundation](https://github.com/AhmedAbdElbary/Hemou/issues/93) | #96 | Hydrogen | Define state isolation, lock recovery, private networking, managed identities and OIDC roles. Validate with mocks, not a live backend. |
| 8 | [#90 Modules](https://github.com/AhmedAbdElbary/Hemou/issues/90) | #93 | Hydrogen | Compose PostgreSQL/vector, durable storage, registry, Container Apps environment, Service Bus and diagnostics. Return a nonsecret mock inventory and failure matrix. |
| 9 | [#91 Platform parity](https://github.com/AhmedAbdElbary/Hemou/issues/91) | #63, #90 | Hydrogen | Prepare protected plan and parity checks. Require operator receipts for the reviewed digest, empty second plan, private access, restore and inference. Give D4 approved environment references only. |
| 10 | [#94 Service Bus](https://github.com/AhmedAbdElbary/Hemou/issues/94) | #76, #91 | Hydrogen | Bind D2's notification contract with managed identity. Verify isolated queues, denied grants, lost acknowledgements and unchanged RabbitMQ behavior. |
| 11 | [#89 Failure stores](https://github.com/AhmedAbdElbary/Hemou/issues/89) | #92, #94 | Hydrogen | Use D4's metrics contract to distinguish native DLQ, MassTransit errors and application dead letters. Require authorized single-ID replay evidence and recovery to zero. |
| 13 | [#98 Rehearsal](https://github.com/AhmedAbdElbary/Hemou/issues/98) | #72, #89, #95, #97 | Hydrogen | Join local recovery, failure stores, tested alerts and the runtime release. Prepare isolated trace, backlog and outage scenarios. Collect operator evidence of recovery, not just synthetic alert results. |
| 14 | [#99 Closeout](https://github.com/AhmedAbdElbary/Hemou/issues/99) | #98 | Hydrogen | Prepare rollback and scoped cleanup review. Reconcile the operator's before/after inventory, retained exceptions and access revocation. Demonstrate local startup without cloud credentials. |

## Review boundaries

- For #67, follow ADR 0008 and use the API test filter plus CI Caddy validation from **Verify**. D1 owns final handler registration and the protected EvalGate check. Do not change the chat wire contract.
- Own proposed `deploy/terraform`, the dedicated infrastructure workflow and cloud transport adapter. D4 owns the Function, runtime release and scoped intake endpoint. Keep migration and application rollout separate from platform provisioning. No worker core edits.
- For #96, #93 and #90, run Terraform formatting, backend-disabled initialization and validation; use only mock providers for offline tests. Do not substitute a real subscription if a mock is missing. Label these outputs non-live.
- **Operator gate:** verify Q5, scope, budget, expiry, current plan digest, protected approval and one authorized state writer. Never copy secrets, binary plans or state into issues. Stop on mismatch and request owner action. Protect D1's benchmark environment from the drill. Abort/expiry cleanup follows the approved safety procedure immediately, even if #98 is unfinished.

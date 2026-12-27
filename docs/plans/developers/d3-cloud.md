# D3: API ingress and optional Azure operations

**Outcome:** unblock real EvalTarget integration early, then prove a private, reversible environment. Local delivery and visual quality must not wait on cloud authorization.

## Coordinator kickoff

```text
Coordinate D3 in AhmedAbdElbary/Hemou. Read docs/plans/developers/d3-cloud.md
and the Developer orchestration section of docs/plans/next-phases.md.
Check #69 before taking #67 and return the ingress handoff to D1 first.
Then check each cloud ticket's live prerequisites independently. Use Hydrogen
for one bounded change at a time. Separate offline plans from authorized
operator actions. Never apply, deploy, inject faults or destroy resources
based on this prompt. Return missing approvals and redacted evidence.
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

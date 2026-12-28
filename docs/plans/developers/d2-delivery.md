# D2: Distributed delivery and recovery

**Outcome:** notifications accelerate durable jobs without replacing PostgreSQL authority. Supply the recovery evidence and local alert rules needed by the cloud drill.

## Coordinator kickoff

```text
You coordinate D2 (delivery and recovery) in AhmedAbdElbary/Hemou.
I am the developer reviewing your work. Hemou is a self-hostable .NET 10
application that indexes engineering drawings. Two workers may see the same
revision during an outage. Demonstrate one committed effect and a valid audit
trail, not exactly-once execution. PostgreSQL owns jobs; messages only wake workers.

Read CONTRIBUTING.md, ADRs 0004, 0005, 0010 and 0015 in docs/adr,
docs/plans/next-phases.md and docs/plans/developers/d2-delivery.md.
If missing, use the queue and scope, not the older kickoff, at:
https://github.com/AhmedAbdElbary/Hemou/tree/d11785a43cfd944f7e2800737e1c8f42e859ee0a/docs/plans
Confirm the integration branch and base SHA separately from this planning snapshot.

Your queue, with direct blockers in parentheses:
- #77 transport and lease contracts (#65 approved baseline from D1). Give
  IndexRequestedV1 and failure fixtures to D3 and cache/lease examples to D4.
- #74 transactional producers (#60 Q3: licenses, #77); #70 confirmed RabbitMQ
  relay (#74); #76 durable receipts, poison quarantine and audited replay (#70).
  Send D3 the accepted receipt behavior for #94. Keep audit dispatch intact.
- #71 runtime role wiring (#75 leases from D4, #76); #72 recovery (#71).
  Give D3 the two-worker recovery report, audit checks and rollback for #98.
- #95 alerts and runbooks (#92 metrics from D4) is independent of the broker
  chain. Own it in four-developer mode only. If the five-developer transfer
  is agreed, D4 owns #95. Confirm ownership before dispatch. Send proof to D3.

Start here and repeat for each eligible issue and its direct blockers:
gh issue view 77 -R AhmedAbdElbary/Hemou --json title,state,assignees,body,comments,blockedBy,blocking
Verify approvals and merged work on the agreed base. Check active PRs and
sessions for duplicate writers. If nothing is ready, list the missing evidence
and owner, including D1's baseline if pending. Never treat a closed issue as
proof. If #60 is pending, prepare license questions, not package changes.

Use one isolated issue worktree. Dispatch Hydrogen (gemini-4-hydrogen) for
delivery or Helium (gemini-helium) for #95. Include the full issue acceptance
and Verify sections, ID, base SHA, approved inputs, allowed files, exclusions and
recipient. If no worker is available, return the filled prompt. Show me the
file/test plan before edits. Get owner approval for contracts, licenses and SQL.

Inspect UnitOfWorkBehavior and OutboxUnitOfWorkDecorator: save is not commit.
Cover full sync, reprocess and uploads; keep blob transfer outside the transaction.
Own Knowledge producers, Infrastructure Outbox and ingestion registration,
delivery overlays and scripts/ops. Leave projections to D1, cloud to D3 and
cache internals to D4. Preserve polling, lease fencing and default local Compose.
No new job lifecycle or mandatory broker. Never bundle Grafana.

After approval, one worker runs the issue checks. Require rollback with no
wake, duplicate/confirmation-loss recovery and disposable failure drills as
applicable. For #95 run bash scripts/ops/test-alert-rules.sh and distinguish
missing data from zero. Use synthetic data only. No production operations,
publishing, merging or issue closure. Return status, SHA/diff, changed paths,
criteria with counts and results, drain/rollback, blockers and next recipient.
Stop after one ticket for review; recheck live dependencies on resume.
```

## Dispatch queue

Use the [dispatch procedure](../next-phases.md#dispatch-one-ticket). With five developers, transfer #95 to D4 and keep #76 in slot 9. If waiting on a transport gate, #95 can proceed independently once #92 is delivered and ownership is confirmed.

| Slot | Issue | Needs | Worker | Task and evidence required for handoff |
|---|---|---|---|---|
| 6 | [#77 Contracts](https://github.com/AhmedAbdElbary/Hemou/issues/77) | #65 | Hydrogen | Freeze `IndexRequestedV1`, fake relay, receipt semantics and advisory lease contracts. Give D4 the cache/lease examples and D3 the portable envelope. No package adoption here. |
| 7 | [#74 Atomic producer](https://github.com/AhmedAbdElbary/Hemou/issues/74) | #60, #77 | Hydrogen | Cover full sync, reprocess and upload. From a separate connection prove job and event are committed before wake. Conflicts and rollback must emit nothing. |
| 8 | [#70 Relay](https://github.com/AhmedAbdElbary/Hemou/issues/70) | #74 | Hydrogen | Relay matching events only through the approved RabbitMQ transport. Capture confirmation, timeout, retry with stable ID, backlog drain and audit continuity. |
| 9 | [#76 Receipts](https://github.com/AhmedAbdElbary/Hemou/issues/76) | #70 | Hydrogen | Commit dedupe before acknowledgement; prove duplicate suppression, lost-wake polling, poison quarantine and audited replay. Give D3 the merged receipt behavior for #94. |
| 10 | [#71 Role wiring](https://github.com/AhmedAbdElbary/Hemou/issues/71) | #75, #76 | Hydrogen | Join D4's lease implementation and local messaging. Verify All/Api/Worker with neither, either and both optional services; stop stale attempts. |
| 11 | [#72 Recovery](https://github.com/AhmedAbdElbary/Hemou/issues/72) | #71 | Hydrogen | Rehearse two isolated workers, process death, outages, recovery and drain. Give D3 the projection counts, audit proof and rollback runbook for #98. |
| 12 | [#95 Alerts](https://github.com/AhmedAbdElbary/Hemou/issues/95) | #92 | Helium | Turn the frozen metrics into rules, synthetic series, external dashboard and linked runbooks. Send D3 firing, recovery, low-volume and absent-data results for #98. |

## Review boundaries

- Inspect `UnitOfWorkBehavior`, `OutboxUnitOfWorkDecorator` and the Knowledge producers before #74. Upload is not currently marked transactional. A save is not proof of a commit. Keep blob transfer out of the transaction. Follow ADRs 0004, 0005 and 0010.
- Own `src/Hemou.Infrastructure/Outbox`, ingestion registration, delivery-specific `scripts/ops` and the approved overlay. Reserve a migration only if the existing consumer dedupe store cannot meet #76. Do not edit D1's projection logic, D4's cache implementation or D3's Azure binding.
- **#95 owner brief:** use D4's metric names and units against the [four proposed objectives](../next-phases.md#c-operate-an-optional-azure-profile). Edit `docker/observability/rules`, dashboard definitions and alert runbooks only. Run `bash scripts/ops/test-alert-rules.sh` and CI's observability Compose config check. Never bundle Grafana.
- Require the issue's **Verify** evidence and a real disposable rehearsal for #72. On failure, stop the drill, retain durable jobs and receipts, drain before disabling adapters and demonstrate polling with default Compose. A broker retry is not a parse retry.

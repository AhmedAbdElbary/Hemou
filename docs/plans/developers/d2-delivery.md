# D2: Distributed delivery and recovery

**Outcome:** notifications accelerate durable jobs without replacing PostgreSQL authority. Supply the recovery evidence and local alert rules needed by the cloud drill.

## Coordinator kickoff

```text
Coordinate D2 in AhmedAbdElbary/Hemou. Read docs/plans/developers/d2-delivery.md
and the Developer orchestration section of docs/plans/next-phases.md.
Confirm whether D4 has taken #95. Check live blockers, starting with #65 for
#77. Dispatch one eligible row to the suggested model using the shared worker
prompt. Keep producer, relay, receipt and runtime changes separate. Return an
evidence-backed handoff or the exact blocker. Never operate on production.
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

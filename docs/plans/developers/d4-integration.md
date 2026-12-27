# D4: Metrics, cache, preview and intake

**Outcome:** deliver the interfaces that let D2 prove recovery, D1 verify the UI and D3 rehearse cloud operations. These are separate branches of the dependency graph, not one long prerequisite chain.

## Coordinator kickoff

```text
Coordinate D4 in AhmedAbdElbary/Hemou. Read docs/plans/developers/d4-integration.md
and the Developer orchestration section of docs/plans/next-phases.md.
Confirm four or five developers before taking UI or alert work. Check #65 for
#92 first. Recompute readiness from live GitHub blockers; if a provider gate is
missing, pick another independently ready row I own. Prepare one Helium or
Hydrogen worker prompt. Report the artifact and recipient at each handoff.
Never claim D5's work or deploy the runtime without separate authorization.
```

## Dispatch queue

Follow the [dispatch procedure](../next-phases.md#dispatch-one-ticket). This table is the **four-developer** allocation. Use the [preview brief](d5-preview.md#dispatch-queue) yourself for #84 and #85 unless both have been explicitly transferred.

| Slot | Issue | Needs | Worker | Task and evidence required for handoff |
|---|---|---|---|---|
| 6 | [#92 Metrics](https://github.com/AhmedAbdElbary/Hemou/issues/92) | #65 | Hydrogen | Publish retrieval-only latency/errors, pending age and distinct unresolved depths. Give names, units, bounded labels and missing-data fixtures to D2 for #95 and D3 for #89. |
| 7 | [#73 Shared cache](https://github.com/AhmedAbdElbary/Hemou/issues/73) | #60, #77 | Hydrogen | Implement exact authorized reuse. Prove two-replica revocation, distinct filters/models, rejected stale writes and bypass when the database epoch is unknown. |
| 8 | [#75 Advisory leases](https://github.com/AhmedAbdElbary/Hemou/issues/75) | #73 | Hydrogen | Verify owner-safe renewal, expiry, successor protection and cancellation on loss. Send D2 the adapter interface and database-fallback results for #71. |
| 9 | [#84 Preview](https://github.com/AhmedAbdElbary/Hemou/issues/84) | #83 | Helium | Use D1's DTO examples for revision selection, provenance, focus, denial and missing-box behavior. Return mock component evidence. |
| 10 | [#85 Overlays](https://github.com/AhmedAbdElbary/Hemou/issues/85) | #84 | Hydrogen | Verify crop, rotation and zoom on PDF and image fixtures. Give D1 the merged UI SHA and mocked results for the separate #86 live comparison. |
| 11 | [#100 Intake](https://github.com/AhmedAbdElbary/Hemou/issues/100) | #91 | Hydrogen | Authorize the sender and source, persist request mapping and job atomically. Verify response-loss retry, conflicting key rejection, rollback and no cross-caller leakage. |
| 12 | [#97 Runtime](https://github.com/AhmedAbdElbary/Hemou/issues/97) | #100 | Hydrogen | Add the isolated Function and role-specific release wiring. Give D3 protected evidence of one migration, identity, nonzero worker, durable restart and rollback for #98. |

**Five-developer alternative:** skip both UI rows. In slot 9 take [#95 Alerts](https://github.com/AhmedAbdElbary/Hemou/issues/95) after #92 using Helium and [D2's alert brief](d2-delivery.md#review-boundaries). Send results to D3. Move #100 and #97 to slots 10 and 11 only with separate migration reservations from D1 and serialized ERD edits. Otherwise retain slots 11 and 12.

## Review boundaries

- Own `Infra/Observability`, `Infra/Caching`, `Infra/Backplane`, scoped intake and Function work. `Infra` means `src/Hemou.Infrastructure`. Coordinate embedding registration with D1 and split-role activation with D2. Keep `CachingServiceRegistration` safeguards until cross-process invalidation is proven. Follow ADRs 0005, 0007, 0008, 0010 and 0015.
- Use the issue's **Verify** filters with real PostgreSQL and the approved optional cache for cross-node behavior. Do not use process-local counters as proof. Distinguish absent telemetry, disabled providers, zero traffic and valid empty results.
- For #100 coordinate the next DbUp suffix and solution/startup editor. The Function calls the scoped endpoint, never Knowledge SQL or the worker queue. #91 supplies references, not release permission. On partial rollout preserve the existing jobs and prior revision; require the authorized operator's rollback evidence.

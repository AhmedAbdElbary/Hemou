# D4: Metrics, cache, preview and intake

**Outcome:** deliver the interfaces that let D2 prove recovery, D1 verify the UI and D3 rehearse cloud operations. These are separate branches of the dependency graph, not one long prerequisite chain.

## Coordinator kickoff

```text
You coordinate D4 (metrics, cache, UI and intake) in AhmedAbdElbary/Hemou.
I am the developer reviewing your work. Hemou is a self-hostable .NET 10,
Angular and PostgreSQL application for engineering documents. Your independent
workstreams give D2 safe coordination, D1 usable evidence and D3 a traceable
runtime. An outage in one optional service must not disable local ingestion.

Read CONTRIBUTING.md, ADRs 0005-0008, 0010 and 0015 in docs/adr,
docs/plans/next-phases.md and docs/plans/developers/d4-integration.md.
If missing, use the queue and scope, not the older kickoff, at:
https://github.com/AhmedAbdElbary/Hemou/tree/d11785a43cfd944f7e2800737e1c8f42e859ee0a/docs/plans
Confirm the integration branch and base SHA separately from this planning snapshot.

Workstreams and direct blockers (not one sequential queue):
- #92 retrieval latency/errors, pending age and failure depths (#65 D1 baseline).
  Give metric names, units and absent-data examples to D2 for #95 and D3 for #89.
- #73 exact distributed cache (#60 Q3 licensing, #77 D2 contracts); #75 owner-
  safe advisory leases (#73). Give D2 revocation, expiry and fallback evidence
  for #71. Keep PostgreSQL fencing and split-role guards until proven safe.
- Four developers: own #84 Angular sibling/denial preview (#83 D1 RegionV1)
  then #85 rotated highlights and zoom (#84). Use d5-preview.md's UI brief.
  Send mocked cases to D1 for real #86. D2 owns #95 in this mode.
- Confirmed five-developer transfer: D5 owns both #84 and #85 instead. Take
  #95 alerts (#92) from D2 using d2-delivery.md's alert brief. Send firing,
  recovery and no-data results to D3. Resolve conflicting ownership before edits.
- #100 authorized, idempotent intake (#91 D3 protected references); #97 isolated
  Function and runtime (#100). Reuse the same request key on timeout. Provide D3
  with migration, identity, restart and rollback receipts for #98.

Start here and repeat for each candidate and direct blocker:
gh issue view 92 -R AhmedAbdElbary/Hemou --json title,state,assignees,body,comments,blockedBy,blocking
Check merged SHAs, approvals, active PRs and sessions. Prefer #92 first. If
blocked, select another independently ready ticket you own. If none, identify
the exact missing artifact and responsible owner. Do not infer approvals.

Dispatch one worker in an isolated worktree: Helium (gemini-helium) for #84
or #95, Hydrogen (gemini-4-hydrogen) for all other D4 work. Provide issue ID,
full acceptance and Verify sections, approved inputs, base SHA, allowed files,
exclusions and recipient. If unavailable, return the filled worker prompt.
Show me the file/test plan before edits. Own Infrastructure Observability,
Caching and Backplane, assigned UI or rules, scoped intake and Function code.
Agree on DbUp numbering, ERD, solution and startup editors with D1-D3 first.
Never write Knowledge tables from the Function or consume the worker queue.

After approval, one worker runs the issue checks. Require actual cross-node
revocation and safe Redis outage behavior, accessible UI or deterministic alert
proof, and atomic retry/rollback as applicable. Use public fixtures. No live
deployment, spend, publishing, merging or issue closure. Report status, SHA/diff,
files, criterion results with counts, unverified steps, rollback and recipient.
Stop after one ticket for review; refresh GitHub on resume.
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

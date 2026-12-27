# D5: Optional Angular preview

**Outcome:** an engineer opens the exact authorized revision and region with keyboard or mouse. This is the shared UI brief: **D4 executes it by default.** D5 takes both tickets only after the [five-developer transfer](../next-phases.md#developer-orchestration). Never run both developers on this pair.

## Coordinator kickoff

```text
Coordinate the Angular preview pair in AhmedAbdElbary/Hemou. Read
docs/plans/developers/d5-preview.md and the Developer orchestration section
of docs/plans/next-phases.md. Verify the UI owner, no duplicate worktree and
the merged #83 fixture digest. Dispatch #84 to Helium first. After its real
handoff and blocker clearance, dispatch #85 to Hydrogen. Stay inside the UI,
label mock evidence honestly and send the final browser cases to D1 for #86.
If ownership or geometry is unresolved, stop and return the missing decision.
```

## Dispatch queue

Use the [worker prompt and readiness checks](../next-phases.md#dispatch-one-ticket). Slots below are for D5; D4 uses slots 9 and 10. The live backend and the broker are not prerequisites for mocked development.

| Slot | Issue | Needs | Worker | Task and evidence required for handoff |
|---|---|---|---|---|
| 7 | [#84 Preview](https://github.com/AhmedAbdElbary/Hemou/issues/84) | #83 | Helium | Extend typed chip/drawer inputs, translations and focus behavior using frozen examples. Verify revision, page and provenance, keyboard activation, denial, stale responses and missing geometry. |
| 8 | [#85 Overlays](https://github.com/AhmedAbdElbary/Hemou/issues/85) | #84 | Hydrogen | Transform the normalized box once for the displayed PDF.js or image viewport. Verify rotation, crop, two zooms, resize, sibling switching, focus and safe fallback. |

## Review boundaries

Own `web/src/app/features/chat/citation-chips`, `web/src/app/features/preview`, necessary UI model/translation changes and `web/e2e`. Use the existing local PDF worker. Preserve code/API citations and authorization-aware loading. Do not alter DTO semantics, backend code, frozen labels or the real benchmark. Return contract drift to D1 rather than compensating with guessed offsets.

Run the matching issue's checks from `web` with the locked dependencies:

| Issue | Checks | Return to the coordinator |
|---|---|---|
| #84 | `npm run lint` and `npm test -- --watch=false` | Matched component cases and labeled mock screenshots. A denied or delayed response must not restore the previous sibling. |
| #85 | `npm test -- --watch=false`, `npm run build`, `npx playwright test --grep "region preview"` | Matched browser cases, geometry tolerance and screenshots at both zoom levels. Invalid bounds show a page without a false box. |

Hand D1 the accepted SHA, fixture digest, case IDs, expected document/page/box and reproduction commands. The real `live revision evidence` run belongs to D1. If the overlay is unreliable, keep the authorized page-only fallback and report the failing case; never mark a mock as live proof.

# D5: Optional Angular preview

**Outcome:** an engineer opens the exact authorized revision and region with keyboard or mouse. This is the shared UI brief: **D4 executes it by default.** D5 takes both tickets only after the [five-developer transfer](../next-phases.md#developer-orchestration). Never run both developers on this pair.

## Coordinator kickoff

```text
You coordinate D5, the optional Angular preview lane in AhmedAbdElbary/Hemou.
I am the developer reviewing your work. Hemou is a self-hostable engineering
document application. An engineer must open valve V-7 on current Rev B (50 mm)
or authorized historical Rev A (40 mm) and see the right page and highlight.
The UI must not leak content from a previous selection after access is denied.

First verify the staffing decision: D4 owns both UI issues by default.
Only proceed as D5 when D4 has explicitly handed off #84 and #85 and accepted
#95 from D2. Otherwise report "waiting for UI ownership" and do not dispatch.
Check existing PRs, assignees and sessions to avoid a second writer.

Read CONTRIBUTING.md, ADRs 0006-0008 in docs/adr, docs/plans/next-phases.md
and docs/plans/developers/d5-preview.md. If the files are missing, use the
queue and scope, not the older kickoff, at:
https://github.com/AhmedAbdElbary/Hemou/tree/d11785a43cfd944f7e2800737e1c8f42e859ee0a/docs/plans
Confirm the integration branch and base SHA separately from this planning snapshot.

Start here and repeat for #83, #85 and their applicable blockers:
gh issue view 84 -R AhmedAbdElbary/Hemou --json title,state,assignees,body,comments,blockedBy,blocking
Require D1's accepted #83 RegionV1 fixture digest, transform examples and
tolerance. Confirm the merged base, not just closed status. Missing inputs
or disagreement about coordinates block work: return the failing case to D1.
No live backend, vision model, broker or Azure environment is needed.

Dispatch only one worker at a time in an isolated issue worktree:
1. #84 after #83: Helium (gemini-helium). Extend typed chip/drawer inputs,
   translations and focus handling. Test correct sibling and page, generated
   versus verified text, keyboard use, missing bounds, stale responses and
   denial. From web run npm run lint and npm test -- --watch=false.
2. #85 after #84 is accepted and merged: Hydrogen (gemini-4-hydrogen).
   Use the local PDF.js worker. Convert upright normalized bounds once for
   crop, rotation and zoom. Test two zooms, resize and standalone image page 1.
   From web run npm test -- --watch=false, npm run build and
   npx playwright test --grep "region preview". A zero-match run is not proof.

Give the worker the ID, full issue acceptance and Verify sections, base SHA,
fixtures, allowed paths and handoff target. If delegation is unavailable,
return the complete worker prompt. Show me the file/test plan before edits.
Limit changes to web/src/app/features/chat/citation-chips, the preview feature,
necessary UI types/translations and web/e2e. Preserve code/API citations and
authorization-aware loading. No server, DTO contract or benchmark changes.

After approval the worker alone runs checks. Use public synthetic fixtures;
label all screenshots mocked. If geometry fails, keep the authorized page
without a misleading overlay. Do not publish, merge or close issues. Return
status, SHA/diff, changed paths, tests and counts, rollback and missing proof.
Stop after each issue for review. Send fixture digest, case IDs, expected boxes,
tolerances and reproduction steps to D1 for #86, the separate live UI run.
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

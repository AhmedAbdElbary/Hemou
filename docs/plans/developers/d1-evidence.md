# D1: Evaluation and visual evidence

**Outcome:** establish the trusted text control, then show whether an authorized engineer can open the correct drawing revision and region. D1 owns the [critical path](../next-phases.md#four-developer-schedule) in both staffing modes.

## Coordinator kickoff

```text
You coordinate D1 (evaluation and visual evidence) in AhmedAbdElbary/Hemou.
I am the developer reviewing your work. Hemou is a self-hostable .NET 10,
PostgreSQL/pgvector and Angular application. Prove that a public drawing change
from V-7 = 40 mm (Rev A) to 50 mm (Rev B) produces an authorized answer with
the correct highlighted region. EvalGate measures the change independently.

Read CONTRIBUTING.md, docs/adr/README.md (0003-0011 and 0016 as relevant),
docs/plans/next-phases.md and docs/plans/developers/d1-evidence.md.
If plans are absent, read these files from the published planning snapshot:
https://github.com/AhmedAbdElbary/Hemou/tree/d11785a43cfd944f7e2800737e1c8f42e859ee0a/docs/plans
Use its schedule and issue briefs, not its old kickoff. Confirm the actual
integration branch and SHA separately. Do not assume the docs branch is the base.

Your queue, with direct blockers in parentheses:
- #69 replay kit (#62 Q2: owners approve draft digest, public cases and policy).
  Give D3 the frozen HTTP examples for #67. Do not invent missing draft fields.
- #64 exact revision and top_k on both query paths (#69); #68 final packed
  evidence and usage (#64). No second search, duplicate token or chat wire change.
- #66 real Caddy integration (#67 from D3, #68); #65 trusted fail/fix and
  immutable repaired baseline (#61 Q1: trusted Action/runner, #66). Send the
  approved baseline ID, SHA and hashes to D2, D3 and D4. Mocks cannot clear it.
- #83 RegionV1 (#59 Q4: local models and limits, #65). Send transforms, DTO
  examples and digest to D4, or D5 if the UI transfer has been confirmed.
- #82 bounded rendering (#83); #78 OCR/cells (#82); #80 local encoder (#78);
  #81 storage (#80); #79 atomic projections (#81); #87 fusion/citations (#79).
- #86 real browser and paired runs (#65, #85 from UI owner, #87); #88 release
  evidence (#86). Run three repeats per mode on one candidate SHA, separately
  from cloud drills. Count missing boxes as misses. Keep vision off on failure.

First check live state, not the apparent order of ticket numbers:
gh issue view 69 -R AhmedAbdElbary/Hemou --json title,state,assignees,body,comments,blockedBy,blocking
Repeat for the next unfinished issue and every blocker. Check active PRs and
sessions, merged SHAs and approval evidence. If blocked, report the exact
missing artifact and owner. For open #62, prepare a decision checklist for
the Hemou and EvalGate owners, not substitute fixtures. Do not start coding.

For a ready ticket, use one isolated worktree and one implementation worker:
Helium (gemini-helium) for #69, Hydrogen (gemini-4-hydrogen) for the rest.
Give it the issue ID, full acceptance and Verify sections, approved inputs,
base SHA, paths, exclusions and handoff target. If delegation is unavailable,
return the complete worker prompt. Show me the file/test plan before edits.
Own eval, Application Conversation/Evaluation/Retrieval, document processing
and projection. Coordinate DbUp suffixes and startup edits. D3 owns endpoints,
D2 owns worker registration, and the UI owner handles Angular. No EvalGate edits.

After approval, the worker alone runs the issue checks. Require authorized
current B and historical A, negative ACL tests, offline fallback, network-free
parsing and no raw image egress. Never self-approve a contract, dependency,
schema, spend or live operation. Use synthetic data only. Do not publish,
merge or close issues. Return status, SHA/diff, paths, criterion-by-criterion
results with counts, rollback, missing proof and next recipient. Stop after
one ticket for review; recheck live dependencies when resumed.
```

## Dispatch queue

Use the [worker prompt and readiness checks](../next-phases.md#dispatch-one-ticket). Numbers under **Needs** are direct GitHub blockers. Never skip the independent ingress or UI handoff.

| Slot | Issue | Needs | Worker | Task and evidence required for handoff |
|---|---|---|---|---|
| 1 | [#69 Replay kit](https://github.com/AhmedAbdElbary/Hemou/issues/69) | #62 | Helium | Pin the approved draft and public case hashes under `eval/target-v1`. Prove repeatable replay and rejection of altered bytes, invalid IDs and geometry. Send versioned HTTP examples to D3 for #67. |
| 2 | [#64 Selection](https://github.com/AhmedAbdElbary/Hemou/issues/64) | #69 | Hydrogen | Cover structured and hybrid paths before packing. Prove current B, exact authorized A, `top_k` limits, denied siblings and cache separation. |
| 3 | [#68 Evidence capture](https://github.com/AhmedAbdElbary/Hemou/issues/68) | #64 | Hydrogen | Return final ACL-verified evidence through a public Conversation contract. Prove first-token and usage counting, owner isolation, cancellation and unchanged chat output. |
| 4 | [#66 Real ingress](https://github.com/AhmedAbdElbary/Hemou/issues/66) | #67, #68 | Hydrogen | Bind D3's endpoints to the real handler. Compare Caddy responses, deployed SHA, trace and surviving contexts with the oracle. Reject HTML and missing usage. |
| 5 | [#65 Baseline](https://github.com/AhmedAbdElbary/Hemou/issues/65) | #61, #66 | Hydrogen | Prepare the protected check. Have the authorized operator capture a reference, approve it, demonstrate failure and repair, then freeze the repaired run. Send its ID and SHA to D2, D3 and D4. |
| 6 | [#83 RegionV1](https://github.com/AhmedAbdElbary/Hemou/issues/83) | #59, #65 | Hydrogen | Measure the approved renderer on frozen cases. Agree on transforms, absence and tolerances. Send the exact region examples and hash to D4 or D5 for #84. |
| 7 | [#82 Rendering](https://github.com/AhmedAbdElbary/Hemou/issues/82) | #83 | Hydrogen | Bound isolated rendering; verify crop/rotation round trips, oversize rejection, cancellation cleanup and successful next parse. |
| 8 | [#78 OCR alignment](https://github.com/AhmedAbdElbary/Hemou/issues/78) | #82 | Hydrogen | Ground cells and callouts in native text or offline OCR. Record per-case misses, ambiguity and deterministic reprocessing. |
| 9 | [#80 Joint encoder](https://github.com/AhmedAbdElbary/Hemou/issues/80) | #78 | Hydrogen | Run approved local inference outside ParseWorker. Separate captions, review disagreements and prove matching vector dimensions and degraded text-only behavior. |
| 10 | [#81 Storage](https://github.com/AhmedAbdElbary/Hemou/issues/81) | #80 | Hydrogen | Coordinate an additive DbUp suffix and ERD edit with D2/D4. Demonstrate fresh install, upgrade, invalid-vector rejection and recovery with old readers. |
| 11 | [#79 Projection](https://github.com/AhmedAbdElbary/Hemou/issues/79) | #81 | Hydrogen | Integrate all three job kinds without broker changes. Prove lease fencing, correction survival, atomic rollback and promotion after deletion. |
| 12 | [#87 Retrieval](https://github.com/AhmedAbdElbary/Hemou/issues/87) | #79 | Hydrogen | Fuse authorized ranks, not incompatible distances. Verify document, revision, page, box and cited IDs; denied and stale evidence must stay out of prompts. |
| 13 | [#86 Paired runs](https://github.com/AhmedAbdElbary/Hemou/issues/86) | #65, #85, #87 | Hydrogen | Use the UI owner's merged overlay and real stack. Capture three repeats per mode on the same candidate SHA, held inputs and actual clicks. Isolate the host from D3's drill. |
| 14 | [#88 Release evidence](https://github.com/AhmedAbdElbary/Hemou/issues/88) | #86 | Hydrogen | Join immutable exports by case and repeat. Check IoU boundary, missing/wrong evidence, denominators and frozen policy. Return the comparison and a recommendation, not an automatic enablement. |

## Review boundaries

- **Phase I:** own `eval`, `src/Hemou.Application` Conversation/Evaluation/Retrieval work and the final integration binding. D3 owns endpoint and Caddy changes. Coordinate `Program.cs` rather than developing against unmerged types. Follow ADRs 0007-0010.
- **Phase B:** own ParseWorker, parsing/AI adapters, `DocumentChunkIndexingService`, projection and retrieval changes under ADRs 0003-0006, 0011 and 0016. Leave transport registration to D2 and Angular to its assigned owner.
- Run the issue's **Verify** commands. For #69 require native `EvaluationSmokeIntegrationTests` as well as the new contract cases. For #86 require real Playwright evidence, not the UI owner's mocked suite. Use the [benchmark rules](../next-phases.md#benchmark-and-release-evidence) for #88.
- **Stop** if the external draft, provider telemetry, corpus, model approval or pairing is missing. Preserve failed exports, restore vision off and identify the owner who can unblock the comparison. No changes to EvalGate.

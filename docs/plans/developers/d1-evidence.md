# D1: Evaluation and visual evidence

**Outcome:** establish the trusted text control, then show whether an authorized engineer can open the correct drawing revision and region. D1 owns the [critical path](../next-phases.md#four-developer-schedule) in both staffing modes.

## Coordinator kickoff

```text
Coordinate D1 in AhmedAbdElbary/Hemou. Read docs/plans/developers/d1-evidence.md
and the Developer orchestration section of docs/plans/next-phases.md.
Check the live blockers for the first unfinished D1 row. Start with the approved
Q2 corpus and draft, never invented payloads. If blocked, return the missing
evidence and owner. Otherwise prepare one worker prompt using the specified
Helium or Hydrogen model. I own the review and approval gates. Keep one writer
on chat and one immutable benchmark. Report the handoff before advancing.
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

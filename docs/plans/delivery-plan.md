# Hemou Sequential Delivery Plan (M1 → M11) — v2 (Credit & Timing Optimized)

**Base Commit:** `e60c33e` (`master` / `origin/develop`)
**Orchestration Pattern:** Coordinator (`gemini-4-neon`, 1x) → Milestone Lead (`claude-opus-5.5`, 15x, phase-gated ≤4 turns) → Coding Worker (`gemini-4-hydrogen`, 1x, self-verified phase batches) → Independent Audit (`gpt-6.1-sol` / `gemini-4-neon`, 1x, tiered Deep/Light)
**Plan Audit Completed:** [Plan Credit & Timing Audit](ghapp://sessions/fc0002e7-cfe1-45e9-a621-b8040ce1a833) (`claude-opus-5.5`, verified 2026-12-01; full report in `credit-timing-audit.md`)

```mermaid
flowchart LR
    C["Coordinator (Neon 1x)<br/>notify_on_idle · budget guard"] -->|"1 kickoff + M(n) digest"| L
    P["Prep Digest (1x)<br/>runs during audit M(n-1)"] -.-> C
    L["Opus Lead (15x)<br/>≤4 turns · ≤30 tool calls<br/>risk-targeted review"] -->|"phase brief (3–5 commits)"| H
    H["Hydrogen Coder (1x)<br/>code + self-verify gate<br/>evidence pinned to SHA"] -->|"1 report/phase (≤40 lines)"| L
    L -.->|"in-turn code-review (1x)"| R["Mechanical Diff Pre-Pass"]
    L -->|"AC sign-off"| C
    C --> A{"Tiered Audit (1x)<br/>Deep: M1 M4 M5 M7 M11<br/>Light: M2 M3 M6 M8 M9 M10"}
    A -->|"mechanical fixes"| H
    A -->|"design findings only"| L
```

## Credit & Timing Controls (Effective M1 Audit & M2–M11)

| Role | Old Plan (Baseline) | Optimized Plan A (Active) | Impact |
| :--- | :--- | :--- | :--- |
| **Opus Lead (`15x`)** | 1–3 commit batches (~12–16 turns/milestone), re-runs builds/tests, reads all diffs (~129k ctx/call) | **≤4 user turns/milestone** (T1 kickoff+Phase A, T2 Gate A+Phase B, T3 Gate B+fixes, T4 sign-off); **≤30 tool calls**; no build/test re-runs when fast-forwarding verified SHA; delegates mechanical diff checks to in-turn 1x `code-review` subagent; personally reviews Domain/SharedKernel, migrations, authz/security & public contracts | Cuts Opus turns **~118 → ~54 (−54%)**, total premium **~2,015 → ~930 (−54%)** |
| **Hydrogen Coder (`1x`)** | Reports per 1–3 commits, occasional fix ping-pongs | **Phase batches of 3–5 commits**; runs full self-verification gate (0 warnings, arch tests, unit tests, Testcontainers once/phase, web tests if `web/` touched, security tests if authz touched, conventions & license check) before reporting **once per phase** (≤40 lines, SHA-pinned evidence, full logs in session files) | Eliminates 3–4 fix round-trips/milestone |
| **Coordinator (`1x`)** | Polling loops, occasional status pings | **Event-driven (`notify_on_idle`)** + read-only `get_session` checks; **never messages Opus for status**; logs actual premium from `assistant_usage_events` after each milestone (**budget guard** pauses before kickoff if projected milestone >85% of remaining allowance); generates **M(n+1) Prep Digest** in parallel during M(n) audit | Saves ~8–15 Opus kickoff calls & removes polling waste |
| **Independent Audit (`1x`)** | Uniform full re-build/re-test on every milestone | **Single authoritative full-suite re-run on final HEAD SHA**; **Deep** audit for M1, M4, M5, M7, M11 (security/architecture/prod heavy); **Light** audit for M2, M3, M6, M8, M9, M10 (auto-escalates to Deep on any red finding); mechanical fixes routed straight to Hydrogen | Cuts wall-clock **19–20 h → 14–15 h (−25–30%)** without losing test or security coverage |
| **402 Quota Protocol** | Unhandled mid-milestone stop | On HTTP 402: Hydrogen commits WIP (`wip:`), writes handoff notes to session files, and pauses cleanly at boundary | Prevents lost context & dirty worktrees |

*(Optional future pilot: **Option B** — running Hydrogen as an in-turn sync `task` subagent inside Opus — could cut premium to ~620 (−69%), at the trade-off of hiding the persistent Hydrogen child session. Kept off by default to preserve user's visible Hydrogen subsession preference unless explicitly opted in.)*

## Standard Kickoff Clauses (M2–M11)

- **Universal Plan-Verify, Plan-Review & Live-Todos Gate (Every Agent & Subsession):**
  1. **Start in `mode: "plan"`:** Every new Opus Milestone Lead (M3–M11) and every Independent Audit subsession launches with `kickoff.mode = "plan"` (and every Opus Lead launches its Hydrogen Coder in `mode = "plan"` for Phase A, or verifies Hydrogen's updated phase plan before coding).
  2. **Verify & update plan first (in-repo `docs/plans/`):** On Turn 1, the session verifies `docs/milestones/M<n>-*.md` + `docs/plans/m<n>-prep-digest.md` against actual repo HEAD (migrations, seams, tests, dependencies), writes/updates its milestone plan in **`docs/plans/m<n>-plan.md`** (and notes updates for `docs/plans/delivery-plan.md`), and initializes its own session **SQL `todos` + `todo_deps`**.
  3. **Review before execution:** Coordinator reviews every Opus Lead's and Auditor's updated plan via `get_session` and approves/rejects via `respond_to_session_plan_v2(..., selected_action: "autopilot")` BEFORE execution starts (and updates `docs/plans/delivery-plan.md` with any accepted plan changes). Opus Lead reviews Hydrogen's updated plan before Phase A coding starts.
  4. **Keep SQL todos live:** Every agent and subsession updates its SQL `todos` (`pending` → `in_progress` → `done`/`blocked`) at every commit, gate, or audit check.
- **Opus Lead Clause:** Launched in `mode: "plan"`, budget ≤4–5 user turns & ≤30 tool calls per milestone. Turn 1 (Plan Mode) verifies the M(n) Prep Digest & spec against repo HEAD, initializes SQL `todos` + `todo_deps`, and proposes the 2–3 phase split (3–5 commits each) for **Coordinator plan review before execution**. Once approved into autopilot, Opus creates Hydrogen (`mode: "plan"`, `notify_on_idle: "always"`), reviews Hydrogen's updated phase plan + SQL todos, and approves it to execute Phase A. Subsequent gate turns update SQL todos, run `git --no-pager diff --stat`, invoke an in-turn 1x `code-review` subagent for mechanical checks, personally inspect Domain/SharedKernel, migrations, authz/security, and public contracts, fast-forward Hydrogen's verified SHA without re-running tests (unless a conflict/edit occurred), and bundle any fixes into the next phase brief. Final turn verifies all ACs against SHA-pinned evidence, marks all SQL todos `done`, and reports once (including any plan deltas for `delivery-plan.md`).
- **Hydrogen Coder Clause:** On Turn 1 (`mode: "plan"`), verify the phase brief against repo HEAD/migrations/seams, update the phase plan with any deltas, initialize SQL `todos` + `todo_deps` for every commit and gate check, and await Opus Lead's plan approval before coding. Update SQL todos at every commit. Work through all commits in the phase brief before replying. Pass the self-verification gate (max 3 self-fix loops): `dotnet build -warnaserror`, `Hemou.Architecture.Tests`, unit tests, Testcontainers integration once/phase, `web/` lint/test/build if touched, security tests if authz touched, Conventional Commits (no Copilot co-author), one type per `.cs` file, private static ordering, permissive licenses only, no secrets. Reply once per phase (≤40 lines, SHAs, AC map, test counts pinned to HEAD SHA, plan deltas if any, full logs in session files). Accept mechanical audit fixes directly from Coordinator.
- **Coordinator / Auditor Clause:** Never ping Opus for status; wait on `notify_on_idle` and inspect via `get_session`. Review and approve every Opus Lead's and Auditor's updated plan via `respond_to_session_plan_v2` BEFORE execution, updating `delivery-plan.md` with any plan adjustments. Log milestone credit actuals from `assistant_usage_events` and check budget guard before starting M(n+1). Auditor starts in `mode: "plan"`, verifies the milestone plan/ACs and initializes SQL `todos` for Coordinator approval, then verifies HEAD SHA == Hydrogen evidence SHA, runs the full suite once, executes Deep or Light checklist, updates SQL todos, and routes mechanical fixes to Hydrogen / design disputes to Opus (≤1 turn).

## Milestone Tracker & Credit Ledger

| Milestone | Tag | Spec Commits | Audit Depth | Branch | Opus Session | Impl Status | Audit Status | Head Commit | Est / Actual Premium (Turn-Billed) |
| :--- | :---: | :---: | :---: | :--- | :--- | :---: | :---: | :--- | :---: |
| M0 | `v0.1.0` | — | Verified | `master` | — | Done | Verified | `e60c33e` | Baseline |
| M1 | `v0.2.0` | 13 (23 actual) | **Deep** | `feature/m1-ingestion-core-open-file-model` | [Hemou M1 Lead (Opus 5.5)](ghapp://sessions/8ab95bc7-5969-4e8d-9138-1997fc594785) | ✅ Done (`177` .NET + `25` web) | ✅ Verified ([Deep Audit](ghapp://sessions/a1b6f523-a075-4fe8-9b4f-7c70ffa614d9)) | `a9056bb` | **315 actual** (Opus 300 / Hyd 13 / Audit 2; *pre-opt*) |
| M2 | `v0.3.0` | 9 | Light | `feature/m2-document-intelligence` | [Hemou M2 Lead (Opus 5.5)](ghapp://sessions/fd558cf4-1a81-4c21-8fca-e31821e28c6e) | 🔄 In Progress (*Plan A: ≤4 Opus turns*) | Pending | — | Est ~70 |
| M3 | `v0.4.0` | 8 | Light | `feature/m3-hybrid-search-cited-answers` | — | Prep Digest Ready (`m003-prep-digest.md`) | Pending | — | Est ~70 |
| M4 | `v0.5.0` | 8 | **Deep** | `feature/m4-identity-authorized-tools` | — | Prep Digest Ready (`m004-prep-digest.md`) | Pending | — | Est ~75 |
| M5 | `v0.6.0` | 7 | **Deep** | `feature/m5-workflows-approvals` | — | Prep Digest Ready (`m005-prep-digest.md`) | Pending | — | Est ~75 |
| M6 | `v0.7.0` | 7 | Light | `feature/m6-audit-observability-evaluation` | — | Prep Digest Ready (`m006-prep-digest.md`) | Pending | — | Est ~70 |
| M7 | `v0.8.0` | 7 | **Deep** | `feature/m7-more-formats-hardening` | — | Prep Digest Ready (`m007-prep-digest.md`) | Pending | — | Est ~75 |
| M8 | `v0.9.0` | 6 | Light | `feature/m8-code-knowledge-track-b` | — | Prep Digest Ready (`m008-prep-digest.md`) | Pending | — | Est ~68 |
| M9 | `v0.10.0` | 6 | Light | `feature/m9-api-contracts-query-router` | — | Prep Digest Ready (`m009-prep-digest.md`) | Pending | — | Est ~68 |
| M10 | `v0.11.0` | 5 | Light | `feature/m10-service-graph-graphrag` | — | Prep Digest Ready (`m010-prep-digest.md`) | Pending | — | Est ~68 |
| M11 | `v1.0.0` | 7 | **Deep** | `feature/m11-production-readiness` | — | Prep Digest Ready (`m011-prep-digest.md`) | Pending | — | Est ~75 |
| **Total** | `v0.1–1.0` | **83** | 5 Deep / 6 Light | Sequential `feature/m<n>-*` | 1 Opus/milestone | 1/11 active | 0/11 done | — | **~930** (down from ~2,015) |

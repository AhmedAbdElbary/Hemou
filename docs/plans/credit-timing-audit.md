# Hemou M1–M11 Credit, Cost & Timing Audit (read-only)

Auditor: `claude-opus-5.5` (5.6 unavailable). Sources: delivery-plan.md, assumptions-register.md, docs/milestones/README.md + M1/M2/M4/M7/M11 §3 Procedure tables, observed telemetry.

## 0. Scaling basis (from specs)

| Item | Value |
| :--- | :--- |
| Commits per spec (§3 table) | M1 13 · M2 9 · M3 8 · M4 8 · M5 7 · M6 7 · M7 7 · M8 6 · M9 6 · M10 5 · M11 7 → **M2–M11 = 70** |
| Effort midpoints | M1 40 h · M2–M11 294 h |
| M2–M11 in "M1-equivalents" | 5.4 (commit-based) – 7.35 (effort-based) |
| M1 progress at telemetry | C0–C8 ≈ 80 % (→ M1-full = observed / 0.8) |
| M1-full Opus | ~86 calls · ~1,256 weighted · ~15 user turns (**1.15 Opus turns/commit, 5.75 Opus calls/turn, ~129k ctx tokens/call**) |
| M1-full Hydrogen | ~220 calls · ~11 turns |
| Spec deps | Strict chain M(n) needs M(n-1) merged (M5←M4, M6←M5, M7←M6, M8←M7, M9←M8, M10←M9) |

Billing assumption (log as A-12, verify on dashboard): premium = **user turn × model multiplier**; tool/subagent calls inside a turn are counted separately at the subagent's multiplier (observed: rubber-duck subagents = 0 turns, 1x).

## 1. Baseline extrapolation (current instructions)

| Role | Turns (M1–M11) | Turn-billed premium | API calls | Multiplier-weighted calls | Share |
| :--- | :---: | :---: | :---: | :---: | :---: |
| Opus Lead (15x) | ~96 (1.15×83 commits) + ~22 kickoff/fix ≈ **118** | **~1,770** | ~550–700 | **8,200–10,500 (mid ~9,350)** | 88 % / 79 % |
| Hydrogen Coder (1x) | ~80 | ~80 | ~1,630 | ~1,630 | 4 % / 14 % |
| Coordinator Neon (1x) | ~143 (13/milestone incl. polling) | ~143 | ~500 | ~500 | 7 % / 4 % |
| Independent Audit (1x) | ~22 | ~22 | ~385 (35/audit, full build+TC) | ~385 | 1 % / 3 % |
| **Total** | **~363** | **~2,015** | **~3,200** | **~11,850** | |

Hemou usage when the 402 hit (M1 ~C5–C8): ~213 turn-premium (Opus 180). **Baseline needs ~9.5× that** → multiple further 402 stalls are near-certain.

Wall-clock (active): M1 ≈ 95 min / ~9.5 commits ≈ 10 min/commit → 83 commits ≈ 13.8 h + 11 audits × ~20 min (3.7 h) + kickoff/handoff gaps (~1.8 h) ≈ **~19–20 h**, plus quota stalls (overnight each). Opus model time is only 10.5/95 min — **time is dominated by Hydrogen + builds/Testcontainers + handoff latency**, cost is dominated by Opus turns.

## 2. Bottlenecks (ranked)

| # | Sev | Bottleneck | Evidence | Cost |
| :-: | :-: | :--- | :--- | :--- |
| 1 | **High** | 1–3 commit batches → 6–10 round-trips/milestone; every Hydrogen reply = Opus user turn at 15x | 12 Opus turns for C0–C8 | ~1,770 of ~2,015 premium |
| 2 | **High** | Fix ping-pong: Hydrogen reports before self-verifying, Opus finds build/test/convention issues → extra turns | 3 fix commits in M1 | ~3–4 Opus turns/milestone |
| 3 | **High** | No budget guard / 402 protocol; quota hit mid-milestone | Nov 30 402 | Days of stall, lost context |
| 4 | **High** | Opus context bloat: ~129k tokens/call, full diffs + logs read by Opus | 8.9M input / 69 calls | Compaction risk, slow turns |
| 5 | Med | Triple test execution (Hydrogen → Opus → Auditor), each with Testcontainers PG17 on 4.8 GB CPU Docker | plan text | ~10–20 min/milestone, extra Opus calls |
| 6 | Med | Coordinator status pings via `send_session_message` to Opus (each = 15x turn) and PowerShell wait loops | 13 coord turns, polling | Wasted 15x + 1x turns |
| 7 | Med | Opus re-reads 20–40 KB spec + codebase at each fresh kickoff | 11 fresh sessions | ~8–15 Opus calls/milestone |
| 8 | Low | Uniform deep audit for low-risk milestones (M9, M10 docs-heavy) | 11 identical audits | ~1 h total |
| 9 | Low | Audit and next kickoff strictly serial with idle gaps | plan | ~10 min/milestone |

## 3. Optimized plan (keeps Opus steers / Hydrogen codes / Neon coordinates+audits)

```mermaid
flowchart LR
    C["Coordinator (Neon 1x)<br/>event-driven: notify_on_idle<br/>budget guard"] -->|"1 kickoff + digest"| L
    P["Prep (Hydrogen 1x)<br/>M(n+1) spec digest & file map<br/>runs during audit M(n)"] -.-> C
    L["Opus Lead 15x<br/>T1 plan+phase brief<br/>T2 gate A · T3 gate B · T4 sign-off"] -->|"1 brief per phase (3–5 commits)"| H
    H["Hydrogen Coder 1x<br/>code + self-verify gate<br/>evidence pinned to SHA"] -->|"1 report per phase"| L
    L -.->|"in-turn code-review subagent (1x)"| R["Diff pre-pass<br/>gpt-6.1-sol 1x"]
    L -->|"final report"| C
    C --> A{"Audit (1x)<br/>Deep: M1 M4 M5 M7 M11<br/>Light: others"}
    A -->|"mechanical fixes → Hydrogen direct"| H
    A -->|"design findings only"| L
```

### 3a. Opus Lead instruction changes
1. **Turn budget: ≤4 user turns/milestone** (T1 kickoff → plan + Phase-A brief; T2 Gate A review + Phase-B brief; T3 Gate B review + final fixes/docs brief; T4 AC sign-off + report). Hard cap 6; exceeding requires noting the reason in the report.
2. **Phase batching:** split the spec's commit table into 2–3 phases of 3–5 commits (e.g. M1 remainder C9–C11 = one phase; M2 = C0–C4 / C5–C9). One Hydrogen brief per phase covering all commits, with explicit AC/file-list per commit.
3. **Do not run builds/tests.** Accept Hydrogen's verification evidence pinned to HEAD SHA; only re-run a single targeted test if evidence is missing/inconsistent.
4. **Review by risk, not volume:** read `git --no-pager diff --stat <base>..HEAD`, then read full diffs only for Domain/SharedKernel, migrations, authz/security, public API contracts. Delegate mechanical diff checks (naming, one-type-per-file, missing tests, warnings) to an **in-turn `code-review` subagent on a 1x model**; Opus reads only its findings.
5. **Tool-call budget ≤30 calls/milestone (≤10 per gate turn)**; never paste full build logs into context.
6. **Accumulate all requested fixes into the next phase brief** — never send a standalone fix message unless the build is red.
7. **402 protocol:** if quota error appears, instruct Hydrogen to commit WIP with `wip:` prefix, write `docs/…/m<n>-handoff` notes in the session files, and stop.

### 3b. Hydrogen Coder instruction changes
1. Report to Opus **once per phase** (single message), never per commit; ask Opus only for genuine design ambiguities (batched).
2. **Self-verification gate before reporting** (loop until green, max 3 self-fix iterations):
   - `dotnet build -warnaserror` (0 warnings) · `Hemou.Architecture.Tests` · unit tests · integration/Testcontainers **once per phase** (targeted per commit) · `ng lint/test/build` only if `web/` touched · security tests if authz touched.
   - `git --no-pager diff --stat` per commit, Conventional-Commit messages, one-type-per-file, no secrets, license check for new packages.
3. Report format (≤40 lines): commit SHAs + subjects, per-commit AC mapping, gate results table with HEAD SHA + test counts, deviations/assumptions, open questions. Full logs saved to session files, not pasted.
4. Audit-found mechanical fixes are taken directly from Coordinator (no Opus turn).

### 3c. Coordinator & Independent Audit changes
1. **Event-driven waiting:** create Opus/Hydrogen sessions with `notify_on_idle: "always"`; use `get_session`/`get_sessions_status` (no turn cost to targets) — **never `send_session_message` to Opus for status**, no PowerShell wait loops.
2. **Budget guard:** after each milestone, query local `assistant_usage_events` and record premium used vs. allowance in delivery-plan.md; pause before kickoff if projected next milestone would exceed 85 % of remaining allowance.
3. **Prep pipelining:** while auditing M(n), run a 1x Hydrogen/Neon prep task producing an M(n+1) digest (ACs, commit table, files to touch, pitfalls, phase split). Opus kickoff consumes the digest (saves ~8–15 Opus calls).
4. **Single test trust anchor:** Auditor runs the full suite once on final HEAD (verify SHA = Hydrogen evidence SHA). Opus never re-runs.
5. **Tiered audit (every milestone still audited):** Deep (full build+TC, AC trace, security, arch, licence) for M1, M4, M5, M7, M11; Light (diff review + AC trace + arch tests + full test once) for M2, M3, M6, M8, M9, M10. Escalate Light→Deep on any red finding.
6. **Findings routing:** mechanical → Hydrogen directly; design/AC disputes → 1 Opus turn.
7. **Stay sequential for code:** specs declare a strict chain, single 4.8 GB CPU Docker can't host parallel Testcontainers/Ollama, and stacking unaudited branches multiplies rebase cost. Parallelize only non-code/no-Docker work (prep digests, docs/ADR drafting).

### 3d. Model-tier matrix

| Activity | Model | Mult | Why |
| :--- | :--- | :---: | :--- |
| Phase planning, design decisions, risky-diff review, AC sign-off | `claude-opus-5.5` | 15x | Judgment pays off; ≤4 turns |
| Code, tests, migrations, UI, docs, self-verify, mechanical fixes | `gemini-4-hydrogen` | 1x | Volume work |
| Mechanical diff pre-pass (in Opus turn) | `gpt-6.1-sol` (code-review agent) | 1x | Offloads 15x reading |
| Coordination, budget guard, prep digest | `gemini-4-neon` | 1x | Bookkeeping |
| Independent audit (Light/Deep) | `gpt-6.1-sol` or `gemini-4-neon` (different from coder) | 1x | Independence at low cost |

Optional "Option B" (max savings, pilot on one low-risk milestone e.g. M9): Opus runs Hydrogen as an **in-turn sync `task` subagent** (model `gemini-4-hydrogen`) so phase work returns without a new Opus user turn → ~2 Opus turns/milestone. Trade-off: no persistent Hydrogen session/visibility, long Opus turns, risk of mid-turn interruption (mitigated by per-commit commits).

## 4. Before vs after (M1–M11)

| Metric | Baseline | Optimized (A) | Δ | Option B |
| :--- | :---: | :---: | :---: | :---: |
| Opus user turns | ~118 | ~54 (12 spent + 2 M1 + 4×10) | −54 % | ~33 |
| **Turn-billed premium (total)** | **~2,015** | **~930** (Opus 810, Hyd 45, Coord 55, Audit 22) | **−54 %** | ~620 (−69 %) |
| Opus weighted calls | ~9,350 | ~5,800 (1,305 M1 + 30×15×10) | −38 % | ~5,000 |
| Total weighted calls | ~11,850 | ~7,850 | −34 % | ~7,000 |
| Active wall-clock | ~19–20 h | ~14–15 h | −25–30 % | ~13 h |
| Opus ctx/call | ~129k | target <80k | — | — |
| 402 stalls expected | several (≥2) | 0–1 (guarded, pausable at milestone boundary) | High→Low | Low |

```chart
{"data":{"values":[{"role":"Opus Lead","plan":"Baseline","premium":1770},{"role":"Hydrogen","plan":"Baseline","premium":80},{"role":"Coordinator","plan":"Baseline","premium":143},{"role":"Audit","plan":"Baseline","premium":22},{"role":"Opus Lead","plan":"Optimized A","premium":810},{"role":"Hydrogen","plan":"Optimized A","premium":45},{"role":"Coordinator","plan":"Optimized A","premium":55},{"role":"Audit","plan":"Optimized A","premium":22}]},"semantic_types":{"role":"Category","plan":"Category","premium":"Count"},"chart_spec":{"chartType":"Stacked Bar Chart","title":"Opus turns drive ~88% of premium; phase batching halves it","subtitle":"Projected turn-billed premium requests, M1–M11","encodings":{"x":"plan","y":"premium","color":"role"}}}
```

### Trade-offs → add to assumptions-register.md

| ID | Assumption / Decision | Risk & mitigation |
| :--- | :--- | :--- |
| A-07 | Opus reviews at 2–3 phase gates (3–5 commits each), ≤4 turns/milestone | Larger review units → 1x code-review pre-pass + risk-targeted reading + independent audit |
| A-08 | Opus does not re-run builds/tests; trusts Hydrogen evidence pinned to SHA; Auditor is the single full re-run | Fabricated/stale evidence → Auditor SHA check + full suite |
| A-09 | Tiered audit: Deep M1/M4/M5/M7/M11, Light others, escalate on red | Missed issue in Light → arch+full tests still run every milestone |
| A-10 | Code milestones stay sequential; only prep digests/docs pipelined | Spec dependency chain + 4.8 GB Docker |
| A-11 | Budget guard + 402 WIP-commit/stop protocol; Coordinator never pings Opus for status | Pause at boundary instead of mid-commit |
| A-12 | Billing model = user turn × multiplier; in-turn subagent calls at their own multiplier | Verify against GitHub billing dashboard after M2; re-baseline |

## 5. Ready-to-copy amendments

**delivery-plan.md — add section "Cost & Timing Controls (from audit 2026-12-01)":**
```
- Opus Lead: ≤4 user turns/milestone (kickoff, Gate A, Gate B, sign-off); ≤30 tool calls; no build/test re-runs; risk-targeted diff review + 1x code-review pre-pass.
- Hydrogen: phase batches of 3–5 commits; one report per phase after self-verification gate (0 warnings, arch, unit, integration once/phase, web if touched, security if authz touched); evidence pinned to HEAD SHA; logs in session files.
- Coordinator: notify_on_idle event-driven waits; no status messages to Opus; budget guard after each milestone (pause if next milestone > 85% of remaining allowance); prep digest for M(n+1) during audit of M(n).
- Audit: every milestone; Deep = M1,M4,M5,M7,M11; Light = others; single full-suite re-run on final SHA; mechanical fixes routed to Hydrogen directly.
- M1 now: collapse C9–C11 into one final phase brief → 1 Gate turn + 1 sign-off turn.
```

**Opus Lead kickoff (append):**
```
COST RULES (Opus is 15x per turn): You have a budget of 4 turns for this milestone. Turn 1: read the provided digest (not the whole codebase), split the commit table into 2–3 phases of 3–5 commits, create the Hydrogen session with notify_on_idle, and send ONE Phase-A brief containing every commit's scope, files, ACs, tests, and the verification gate. Turns 2–3: on each Hydrogen phase report, run `git --no-pager diff --stat`, launch one in-turn code-review subagent on a 1x model for mechanical checks, personally read only Domain/SharedKernel, migrations, authz/security and public-contract diffs, then send ONE message combining all fixes + the next phase brief. Do not run builds or tests; rely on Hydrogen's SHA-pinned evidence unless inconsistent. Turn 4: verify every AC against evidence and report to the Coordinator once. Keep ≤30 tool calls; never paste full logs. If you hit HTTP 402, tell Hydrogen to commit WIP and stop, then report.
```

**Hydrogen kickoff (append):**
```
Work through ALL commits in the phase brief before replying. Before replying, run the gate and fix failures yourself (max 3 iterations): dotnet build -warnaserror; Hemou.Architecture.Tests; unit tests; integration/Testcontainers once per phase; ng lint/test/build only if web/ changed; security tests if authz changed; git diff --stat per commit; Conventional Commits; one type per file; no secrets; licence check for new packages. Reply ONCE per phase (≤40 lines): SHAs+subjects, commit→AC map, gate table with HEAD SHA and test counts, deviations/assumptions, batched questions. Save full logs to your session files dir. Accept mechanical audit fixes directly from the Coordinator.
```

**Coordinator / Auditor (append):**
```
Wait via notify_on_idle and get_session(s_status); never message Opus for status; no shell wait loops. After each milestone, record premium used from assistant_usage_events in delivery-plan.md and apply the 85% budget guard. During audit of M(n), run a 1x prep task producing the M(n+1) digest. Auditor: verify HEAD SHA matches Hydrogen evidence, run the full suite once, Deep audit for M1/M4/M5/M7/M11, Light otherwise; route mechanical fixes to Hydrogen, design issues to Opus (1 turn).
```

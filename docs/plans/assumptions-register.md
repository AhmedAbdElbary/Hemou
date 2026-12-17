# Hemou Assumptions & Decisions Register

Maintained continuously across Milestones M1–M11 for user review.

## Orchestration & Branching Context

```mermaid
flowchart TB
    subgraph Roles["3-Tier Execution &amp; Audit Architecture"]
        Coord["Coordinator (Gemini 4 Neon)<br/>Plan, Todos, Assumptions, Milestone Audits"]
        Lead["Milestone Lead (Claude Opus 5.5)<br/>Steers commits, reviews diffs, gates quality"]
        Coder["Coding Worker (Gemini 4 Hydrogen)<br/>Writes code, migrations, tests &amp; UI"]
        Audit["Independent Auditor (Read-Only)<br/>Verifies ACs, DDD arch tests, security &amp; build"]
    end

    Coord -->|"Kickoff M(n) stacked on M(n-1)"| Lead
    Lead -->|"Commit-level instructions"| Coder
    Coder -->|"Commits + build/test logs"| Lead
    Lead -->|"Milestone report + assumptions"| Coord
    Coord -->|"Audit request"| Audit
    Audit -->|"Findings / Sign-off"| Coord
    Coord -. "Fixes if needed" .-> Lead
```

## Baseline Assumptions (Pre-M1)

| ID | Category | Assumption | Context & Rationale | Impact / Reversible? | Milestone |
| :--- | :--- | :--- | :--- | :--- | :---: |
| **A-01** | Git & Safety | Start M1 from `master` (`e60c33e`, identical to `origin/develop`) and stack each milestone on a dedicated branch `feature/m<n>-<slug>` without pushing to `origin` or mutating the user's primary checkout (`D:\Work\repos\enterprise-ai-assistant\hemou`). | User's primary checkout is on local `develop` (`00c4601`) with uncommitted `.env.example` and `web/package-lock.json`; PRD rule 7 forbids unapproved pushes and user plans to review all deliverables personally. | Low risk; fully reversible. User can review every branch/commit before merging/pushing. | M1–M11 |
| **A-02** | Orchestration | Create one fresh **Opus 5.5** lead session per milestone (sequentially), each spawning a **Gemini 4 Hydrogen** coding subsession for implementation commits. | Each milestone spans 25–55 files and 5–11 commits; isolating one Opus lead per milestone prevents context saturation while strictly enforcing Opus steering + Hydrogen coding + Neon auditing. | Higher reliability & cleaner commit history per milestone. | M1–M11 |
| **A-03** | Hardware & Testing | Automated tests use Testcontainers (PostgreSQL 17 + `pgvector`) and mocked/fake AI endpoints in fast suites, plus targeted smoke checks against local Ollama (`llama3.2:3b`, `qwen3-embedding:0.6b`) within the ~4.8 GB Docker RAM / CPU ceiling. | Avoids OOM and multi-minute CPU LLM timeouts in CI/automated test loops while proving real integration where required. | High fidelity without flaking on CPU-only hardware. | M1–M11 |
| **A-04** | Licensing | Strictly permissive OSS only (MIT / Apache-2.0 / BSD / ISC) for all bundled libraries and containers (`SeaweedFS`, `PdfPig`, `Markdig`, `pdfjs-dist`, `Prometheus` + `Alertmanager`, `Apache JMeter`, MIT `Mediator` or in-house dispatcher, `NetArchTest.Rules`/`ArchUnitNET`). | Avoids AGPLv3 (`MinIO`, `Grafana`, `k6`) and commercial licenses (`MediatR` v13+, `NBomber`). | Safe for public portfolio and enterprise adoption. | M1–M11 |
| **A-05** | PRD Open Questions | Apply PRD §13 defaults: Q1 = Mock internal API only in v1; Q2 = Local folder + Git connectors first (SharePoint/OneDrive deferred); Q3 = Certificate expiry answered via structured queries (no proactive notifications in v1). | Recorded in `docs/PRD.md` as defaults pending user confirmation; avoids speculative scope expansion. | Easy to extend in post-v1.0 milestones. | M1–M11 |
| **A-06** | Documentation | Record milestone-level implementation assumptions both in-repo (`docs/assumptions-and-decisions.md`) and in this session register with context and diagrams. | Ensures assumptions are permanently versioned with deliverables for the user's independent review. | Zero runtime overhead; full auditability. | M1–M11 |
| **A-07** | Model Catalog | User requested **Opus 5.6** for the credit & timing plan audit, but `claude-opus-5.6` is not available in the runtime model catalog; used **`claude-opus-5.5`** (latest available Opus). | Only `claude-opus-5.5` and `claude-opus-4.8-fast` exist in the Opus family in this environment. | Same Opus-tier analytical quality; noted transparently for user review. | Plan Audit |
| **A-08** | Credit & Batching | Opus Lead reviews at **2–3 phase gates** (3–5 commits per phase), capped at **≤4 user turns and ≤30 tool calls/milestone**, delegating mechanical diff checks to an in-turn 1x `code-review` subagent and reading only risky diffs (Domain, migrations, authz, contracts). | Observed telemetry showed Opus `15x` user turns accounted for ~88% of projected premium (~1,770 / 2,015); phase batching cuts premium by ~54% while keeping Opus steering & review intact. | Larger review batch mitigated by Hydrogen self-verification gate, 1x pre-pass, and independent audit. | M2–M11 |
| **A-09** | Single Test Anchor | Opus does **not** re-run builds/tests when fast-forwarding Hydrogen's verified HEAD SHA (re-runs only if Opus edits code or resolves a conflict); the Independent Auditor performs the single authoritative full-suite re-run on final HEAD. | Eliminates triple Testcontainers PG17 + `ng test` runs on 4.8 GB CPU Docker (~10–20 min/milestone saved) while maintaining independent verification. | SHA pinning prevents stale or fabricated test evidence. | M1–M11 |
| **A-10** | Tiered Audits | Every milestone is independently audited; **Deep** audit for high-risk milestones (`M1, M4, M5, M7, M11`) and **Light** audit (diff + AC trace + arch tests + full test suite once) for `M2, M3, M6, M8, M9, M10`, with automatic escalation to Deep on any red finding. Mechanical audit fixes route directly to Hydrogen. | Focuses audit effort where security/architecture/ops risk is highest while keeping 100% test & AC verification on every milestone. | Reversible per milestone; zero skipped audits. | M1–M11 |
| **A-11** | Sequential Code + Pipelined Prep | Code milestones remain strictly sequential; only non-code/no-Docker **M(n+1) Prep Digests** run in parallel during M(n) audit. | Milestone specs form a strict dependency chain and 4.8 GB CPU Docker cannot safely run parallel Testcontainers/Ollama stacks; prep digests save ~8–15 Opus kickoff calls. | Zero rebase/OOM risk; faster handoffs. | M1–M11 |
| **A-12** | Quota Guard & 402 Protocol | Coordinator uses event-driven `notify_on_idle` (never pings Opus for status), logs actual premium from `assistant_usage_events` after each milestone, pauses before starting M(n+1) if projected spend exceeds 85% of remaining allowance, and applies a clean `wip:` commit + handoff protocol on HTTP 402. | Prevents mid-milestone quota stalls like the Nov 30 HTTP 402 event. | Fully reversible; gives user clear checkpoint control. | M1–M11 |
| **A-13** | Billing Formula & Option B | Credit projections assume Copilot billing = `user turn × model multiplier` (in-turn subagent calls at their own multiplier). **Option A** (visible Hydrogen subsession, ~930 premium) is active; **Option B** (Hydrogen as in-turn sync subagent, ~620 premium) is deferred as an optional pilot pending user approval. | Local SQLite records `request_multiplier` (`15x` Opus, `1x` Hydrogen/Neon/GPT) but not the account's exact monthly ceiling. | Verify actual billed count on GitHub billing dashboard after M2 and re-baseline if needed. | M1–M11 |
| **A-14** | Plan-Review Gate & Live Todos | Every milestone lead (Opus), coding worker (Hydrogen), and audit subsession launches in **`mode: "plan"`** (verifying & updating its plan against repo HEAD and initializing SQL `todos` + `todo_deps` first). **Coordinator reviews & approves** every Opus Lead and Auditor plan via `respond_to_session_plan_v2` before execution; **Opus Lead reviews & approves** Hydrogen's plan before coding. Every session keeps its SQL `todos` updated live. | User-directed governance rules ("let it verify the plan and update it first and all should make todoloist updated" + "you should review their updated plan before excusion"). | Adds minimal cost (~0–1 Opus turn for Hydrogen plan sign-off; Coordinator plan approval transitions Opus directly from `plan` → `autopilot` at 0 extra turns). | M2–M11 |

---

## Per-Milestone Assumptions Log

### Milestone M1 (`v0.2.0`, `feature/m1-ingestion-core-open-file-model` @ `a9056bb`) — ✅ Deep Audit PASS
- **Full in-repo register:** `docs/assumptions-and-decisions.md` (51 entries `A-01`–`A-51`, 3 Mermaid diagrams: layered bounded contexts, per-document X1 sequence, and `IngestionJob`/`Document` state machines).
- **Verified M1 deliverable (`a9056bb`, 23 Conventional Commits, 0 Copilot trailers):**
  - `dotnet build -warnaserror`: **0 warnings / 0 errors**; `dotnet test`: **177/177 passed** (Domain 24, Application 3, Architecture 68, Infrastructure 54 incl. pgvector Testcontainers, API 28); `web/`: lint, **25/25** tests, build pass.
  - Roslyn syntax scan across **200 `src/` C# files**: **0 multi-type files**.
  - Audit remediations verified (`9975eb2`, `fcb5481`, `a9056bb`): migration `0002` lease UUID + background renewal + claim-fenced updates/commits, per-attempt resumable job counters, hard `MaxTokens` oversized-word binary-search splitting (2,000-char word → 512 + 89 tokens), post-commit `DocumentIndexingCompleted` event, and commercial `gitleaks-action@v2` replaced with pinned MIT `gitleaks` CLI `v8.30.1` (SHA-256 independently matched upstream).
- **Key M1 assumptions & known gaps preserved for your review:**
  - Per-context Postgres schemas (`knowledge.*`, `retrieval.*`, `hemou_meta.schemaversions`), Decision X1 shared-UoW `IDbSession`, `Mediator.SourceGenerator 3.0.2` (MIT) with non-generic `DomainEventNotification` (`MSG0005`), pre-M4 `EnableAdminEndpoints` fail-fast gate + `404` ACL parity.
  - Known gaps (honestly documented): no remote push/GitHub CI run yet (local `v0.1.0` tag at `00c4601`); encrypted PDF branch handled without automated fixture (`PdfPig` builder limitation); `S3BlobStore` unit-tested with fake `IAmazonS3` (live SeaweedFS verified in M7); rare orphan blob bytes on DB rollback.
  - **Final M1 Credit Actuals (pre-optimization baseline):** Opus `20` turns (`300`) + Hydrogen `13` turns (`13`) + Deep Audit `2` turns (`2`) = **`315` turn-billed premium** (`1,968` weighted calls). Confirms why **Optimized Plan A** starts on M2.

*(M2–M11 entries appended after each milestone completes and passes audit.)*

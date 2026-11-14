# M9 Prep Digest — API Contracts & Query Router (`v0.10.0`)

**Spec:** `docs/milestones/M009-api-contracts-query-router.md` | **Domain Model:** `docs/domain-model.md`
**Branch:** `feature/m9-api-contracts-router` (branched from verified M8 HEAD)
**Primary PRD IDs (2):** `FR-DEV-3`, `FR-RET-5`
**Extensions:** `FT-1`/`FT-5`/`FT-6`, `FR-RET-4` (`api_specs` profile, `simple` FTS), `FR-EVAL-1` (≥15 Track B golden questions)
**Audit Depth:** Light (escalate on red)

---

## 1. Recommended 2-Phase Split (≤3–4 Opus Turns)

| Phase | Spec Commits | Scope & Core Deliverables | Key Gate Checks |
| :---: | :---: | :--- | :--- |
| **Phase A** | **C1, C2, C3** | DbUp migrations (`api_contracts` with `dependency_fingerprint` & `security_schemes_json`, `api_operations` with `effective_auth_requirements_json` where missing=`"unknown"`, never `"anonymous"`); `ApiContract` aggregate + lifecycle orchestration (`SyncRepositoryContractsCommand`, dependency-fingerprint change detection, deletion, ACL-only sync via M6 outbox V1 events); `ImmutableSnapshotRefResolver` (**exclusively** inside immutable repo snapshot bundle — rejects absolute paths, ALL URI schemes incl. `file:`, UNC paths, escaping symlinks/junctions; caps ref file count, total bytes, expanded nodes, depth, time); pinned permissive parsers: `Microsoft.OpenApi` v2 + `Microsoft.OpenApi.YamlReader` (MIT, 3.0/3.1), `ByteBard.AsyncAPI.NET.Readers` (Apache-2.0, 2.x/3.x ops/actions), `protobuf-net.Reflection` (Apache-2.0); `api_specs` profile + idempotent Retrieval outbox consumer + `/api/contracts*` | `dotnet build -warnaserror`, `Hemou.Architecture.Tests`, zero-network/zero-escape `$ref` SSRF tests, auth-scheme fixtures (inheritance/OR/AND/anonymous/unknown), dependency-fingerprint + ACL-revocation + outbox replay tests |
| **Phase B** | **C4, C5, C6 + assumptions** | Multi-index `IQueryRouter` (`RuleAndLlmQueryRouter`: deterministic-first, **LLM classification OFF by default**, preserves M3 structured metadata routing, bounded concurrency/candidates/cancellation, manual overrides); `HybridSearchQuery` embeds per profile with each profile's model, **ACL pre-filters before ranking in EVERY branch**, fuses via **rank-only RRF**; CI-enforced routing fixture suite + 4.8 GB CPU benchmark (p95 <500 ms, TTFT <8 s); Angular `ApiContractsComponent` + Chat scope selector (`Auto`/`Docs`/`Code`/`API Specs`) + profile badges; `samples/repos/` (`order-api.yaml`, `order-events.yaml`, `billing.proto`), ≥15 Track B golden eval questions, ADR `0013`, docs, `docs/assumptions-and-decisions.md` | Full `dotnet test`, CI routing-regression fixture gate, CPU benchmark, `ng lint/test/build`, Playwright smoke test |

# M8 Prep Digest — Code Knowledge (Track B, `v0.9.0`)

**Spec:** `docs/milestones/M008-code-knowledge-track-b.md` | **Domain Model:** `docs/domain-model.md`
**Branch:** `feature/m8-code-knowledge` (branched from verified M7 HEAD)
**Primary PRD IDs (2):** `FR-DEV-1`, `FR-DEV-2`
**Extensions:** `FT-1`/`FT-5`/`FT-6` (code extensions), `FR-ING-2`/`FR-ING-6`, `FR-RET-4` (`code` profile, `simple` FTS, context-neutral source identity), `FR-CHAT-2` (explicit `code` chat mode + `repo/path:Lx-Ly@commit`)
**Audit Depth:** Light (escalate on red)

---

## 1. Recommended 2-Phase Split (≤3–4 Opus Turns)

| Phase | Spec Commits | Scope & Core Deliverables | Key Gate Checks |
| :---: | :---: | :--- | :--- |
| **Phase A** | **C1, C2, C3** | DbUp migrations (`software_knowledge.{code_repositories, code_snapshots, code_units, code_symbols}` + trigram index, strictly independent of `knowledge.*`; Retrieval migration adding context-neutral `source_context`, `source_entity_id`, code locator JSONB); `Repository` & `CodeUnit` aggregates (`LineRange` `>=1` and `start<=end`, `AclFingerprint`, repo ACL propagation, zero raw credentials in state/events); hardened `GitRepositoryConnector` (**controlled Git env**: hooks/filters/submodules/LFS/credential helpers disabled, global/system config ignored, blob read without checkout where possible, blob-filtered partial fetch + bounded fallback, repo/object/download/disk/file-count quotas & deadlines, offline snapshot storage, **ACL-only sync without re-embedding**) | `dotnet build -warnaserror`, `Hemou.Architecture.Tests`, malicious-repo security tests (hooks/filters/submodules/LFS/oversized/symlinks), ACL-only revocation on unchanged commit (0 embedding calls) |
| **Phase B** | **C4, C5, C6 + assumptions** | `RoslynCSharpAstParser` (MIT, syntax-only) + `TreeSitterAstParser` (`TreeSitter.DotNet` 1.3.0 MIT for TS/JS/Python/Go — gated on maintenance review + `win-x64`/`linux-x64` tests, fallback = pinned isolated Tree-sitter CLI host; lexer/line is `DEGRADED` and never passes AST ACs); `code` index profile (`simple` FTS, mixed embedding model/dim isolation); `/api/code/*` + `/api/code/snapshots/{repo}/{commit}/{*path}` (offline immutable preview); explicit chat `code` mode + `repo/path:Lx-Ly@commit`; Angular `CodeCitationsComponent` & `CodeExplorerComponent`; `samples/repos/` (`order-service` C#, `billing-service` TS, `notification-worker` Python), ADR `0012`, docs, `docs/assumptions-and-decisions.md` | Full `dotnet test`, mixed-profile dim-isolation test, immutable citation preview after modify AND delete, `ng lint/test/build` |

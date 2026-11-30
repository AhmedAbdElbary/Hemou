# M8: Code Knowledge (Track B)

---

## 1. Target

- **Goal and business value:** Launch Track B (Software Engineering Knowledge) by introducing the `SoftwareKnowledge` bounded context: ingesting Git repositories incrementally by commit SHA, parsing source code via AST (Roslyn for C#, Tree-sitter for TypeScript/JavaScript/Python/Go) into symbol-aware chunks and searchable symbol catalogs, and enabling developers to query codebases with exact file, line-range, and commit citations under repository-level ACLs.
- **User stories covered:** Foundation for **US-7** (enables symbol-level codebase search and exact code citations; API contracts and blast-radius service graph follow in M9–M10).
- **Release tag:** `v0.9.0`
- **In-scope PRD requirement IDs (primary owner — 2 IDs):**
  - Track B Software Engineering Knowledge: `FR-DEV-1`, `FR-DEV-2`
- **Explicit extensions of earlier PRD IDs:**
  - `FT-1`, `FT-5`, `FT-6`: registers source-code file types (`.cs`, `.ts`, `.js`, `.py`, `.go`, `.sql`, `.csproj`, `Dockerfile`) in `FormatRegistry`.
  - `FR-ING-2`, `FR-ING-6`: adds `GitRepositoryConnector` and symbol-enriched embedding text (`repo · path · symbol signature · body`).
  - `FR-RET-4`: activates the second index profile, `code`, with `simple` FTS configuration (preserving exact identifiers like `ApprovalRequest` or `FindByIdAsync` without English stemming), code-appropriate chunk limits, and a context-neutral source identity + code locator in Retrieval-owned contracts/migrations.
  - `FR-CHAT-2`: adds an explicit, user-selected **`code`** mode/profile in chat (automatic routing stays in M9) and extends immutable citations to the exact format `repo/path:Lx-Ly@commit` backed by offline-available commit snapshots.
- **Explicitly out of scope:**
  - OpenAPI / AsyncAPI / Protobuf contract indexing and `IQueryRouter` cross-index routing (M9)
  - Service dependency graph, GraphRAG, and impact/blast-radius explorer UI (M10)
  - Live Git webhook push triggers (scheduled/manual incremental sync by commit SHA in M8)

---

## 2. Entry criteria and dependencies

| Dependency | Requirement |
| :--- | :--- |
| Earlier milestones | M7 (`v0.8.0`) merged on `develop`: full multi-profile `Retrieval`, `FormatRegistry`, Keycloak RBAC/ACLs, audit outbox, hardened API |
| AST parsers (permissive OSS) | `Microsoft.CodeAnalysis.CSharp` (Roslyn, MIT) for C#; **`TreeSitter.DotNet` 1.3.0** (MIT — `win-x64` and `linux-x64` native libraries for TypeScript, JavaScript, Python, and Go verified). Two mandatory gates before implementation: (1) maintenance review and (2) execution tests on both `win-x64` and `linux-x64`. Fallback if a gate fails: a pinned, isolated Tree-sitter CLI host that preserves full AST semantics. Lexer/line chunking is an explicitly **DEGRADED** mode and never satisfies the AST acceptance criteria |
| Git client | Controlled Git execution environment (LibGit2Sharp MIT or bounded `git` CLI wrapper) with hooks, filters, automatic submodule/LFS processing, and credential/external helpers disabled, ignoring any inherited global/system Git config, and reading committed blobs directly without a working-tree checkout where possible |
| Synthetic multi-repo fixture | Sample multi-service synthetic Git repositories committed under `samples/repos/` (e.g. `order-service` in C#, `billing-service` in TypeScript, `notification-worker` in Python) so M8–M10 are 100% reproducible |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 + DDD rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Database migrations for `SoftwareKnowledge` repos, commit snapshots, code units/symbols & Retrieval context-neutral source identity | `src/Hemou.Infrastructure/Persistence/Migrations/` | DbUp migrations adding `SoftwareKnowledge` tables (strictly independent of `Knowledge` tables): `code_repositories` (id, name, remote_url, branch, last_synced_commit_sha, acl_hash, allowed_principals, updated_at), `code_snapshots` (repository_id, commit_sha, relative_path, blob_hash — keeps indexed source snapshots available offline for immutable citations), `code_units` (id, repository_id, relative_path, language, file_hash, commit_sha, line_count, allowed_principals; unique per repo and path), `code_symbols` (id, code_unit_id, repository_id, kind, fully_qualified_name, signature, doc_comment, start_line, end_line, allowed_principals; trigram index on `fully_qualified_name`); plus Retrieval-owned migration extending `chunks` with a context-neutral source identity (`source_context`, `source_entity_id`) and code locator JSONB (`repo`, `path`, `commit_sha`, `start_line`, `end_line`, `symbol_name`) | — | Testcontainers migration test verifying unique constraints, offline snapshot retention, symbol indexes, and Retrieval context-neutral projection columns | Within budget (2–3 migration files) |
| **C2** | `SoftwareKnowledge` Domain aggregates & invariants (`FR-DEV-1`, `FR-DEV-2`) | `src/Hemou.Domain/SoftwareKnowledge/` | Domain aggregates: `Repository` (`RepoId`, `RemoteUrl`, `Branch`, `CommitSha`, `AclFingerprint`, `AccessControlList`; enforces valid sync state, detects ACL-only changes separately from commit changes, and propagates ACL to all child `CodeUnit`s), `CodeUnit` (`CodeUnitId`, `RepositoryId`, `RelativePath`, `Language`, `FileHash`, `SymbolDescriptor` VOs: `SymbolKind`, `FullyQualifiedName`, `Signature`, `LineRange`; enforces that start line is at least 1 and never exceeds end line); domain events (`RepositorySynced`, `RepositoryAclChanged`, `CodeUnitIndexed`, `CodeUnitRemoved`); repository interfaces (`IRepositoryStore`, `ICodeUnitRepository`) | — | Domain unit tests for `Repository` sync & ACL-fingerprint invariants, `LineRange` validation, and ACL inheritance to `CodeUnit` | **Flag (>5 files):** two aggregates + VOs + domain events + repo interfaces |
| **C3** | Hardened, bounded Git repository connector with incremental SHA & ACL-only sync (`FR-DEV-1`) | `src/Hemou.Application/SoftwareKnowledge/`, `src/Hemou.Infrastructure/SoftwareKnowledge/Git/` | Application: `IGitSyncService` port, `SyncRepositoryCommand`, `ListRepositoriesQuery`; Infrastructure: `GitRepositoryConnector` (**controlled Git environment**: disables hooks, smudge/clean filters, automatic submodule and LFS processing, and credential/external helpers; ignores inherited global/system config; reads committed blobs directly without a working-tree checkout where possible; uses **blob-filtered partial fetch** where the server supports it with a bounded fallback where it doesn't; enforces quotas on repository size, object size, download bytes, workspace disk, and file count, plus deadlines and cancellation; respects `.gitignore` and exclude globs; skips binaries; diffs commits incrementally; persists offline source snapshots in blob store; **detects ACL-only changes separately from commits** and propagates them to repository listings, code units, symbols, chunks, and previews **without re-embedding**; redacts credentials from URLs/logs), `EfRepositoryStore` | `Hemou:CodeKnowledge:{WorkspaceRoot, MaxRepoBytes, MaxObjectBytes, MaxDownloadBytes, MaxWorkspaceDiskBytes, MaxFileCount, MaxFileSizeBytes, SyncTimeoutSeconds, ExcludeGlobs, DefaultCloneDepth, Repositories:[{Name, RemoteUrl, Branch, AllowedPrincipals, CredentialSecretName}]}` | Testcontainers + local bare Git repo tests: incremental diff sync, deletion cleanup, `.gitignore` honored, **malicious-repository security tests** (malicious hooks/filters/submodules/LFS/oversized objects/symlinks neutralized), **ACL-only sync test** (revoking access on an unchanged commit propagates across listings/units/symbols/chunks/previews with 0 embedding calls) | **Flag (>5 files / >200 lines):** hardened Git connector + partial fetch/quotas + ACL-only propagation + EF repo |
| **C4** | AST-aware code parsers (Roslyn + TreeSitter.DotNet) & `code` index profile (`FR-DEV-2`, `FR-RET-4`) | `src/Hemou.Application/SoftwareKnowledge/`, `src/Hemou.Infrastructure/SoftwareKnowledge/Parsing/`, `src/Hemou.Infrastructure/Retrieval/` | Application: `IAstCodeParser` port, `CodeChunker`; Infrastructure: `RoslynCSharpAstParser` (syntax-only), `TreeSitterAstParser` (`TreeSitter.DotNet` 1.3.0 MIT for TS/JS/Python/Go — gated on maintenance review + `win-x64`/`linux-x64` execution tests; pinned isolated Tree-sitter CLI host fallback preserving AST semantics; lexer/line chunking is explicitly `DEGRADED` and never passes AST ACs), `EfCodeUnitRepository`; `Retrieval` projection writer/handler accepting Retrieval-owned context-neutral source identity + code locator to rebuild `code` profile `ChunkProjection` (distinct embedding model & dimension supported per profile with strict dimension isolation; `simple` FTS; ACL copied onto every chunk) | `Hemou:Knowledge:IndexProfiles:code:{EmbeddingModel, EmbeddingDimensions, FullTextConfig ('simple'), Chunking:{TargetTokens, MaxTokens, OverlapTokens}}` | Unit tests for Roslyn & `TreeSitter.DotNet` on both `win-x64` and `linux-x64`; Testcontainers **mixed-profile test** (different embedding model & dimension for `docs` vs `code`, per-profile embedding for both documents and queries, dimension isolation enforced) | **Flag (>5 files / >200 lines):** Roslyn + Tree-sitter parsers + mixed-profile `code` projection |
| **C5** | Code search API, immutable commit-pinned citations, explicit chat `code` mode & Angular Code Explorer (`FR-DEV-2`, `FR-CHAT-2`) | `src/Hemou.Application/SoftwareKnowledge/`, `src/Hemou.Application/Conversation/`, `src/Hemou.Api/Endpoints/`, `web/src/app/features/code/` | Dapper read query `SearchCodeSymbolsQuery` (ACL pre-filtered in SQL); API endpoints: `GET /api/code/repositories`, `POST /api/code/repositories/{name}/sync` (`Admin`), `GET /api/code/symbols`, `GET /api/code/snapshots/{repo}/{commit}/{*path}` (resolves immutable previews by **repo, path, and commit** from offline snapshot storage, ACL-checked); explicit user-selected **`code` mode/profile** in chat (automatic routing stays in M9); immutable citation format **`repo/path:Lx-Ly@commit`**; Angular `CodeCitationsComponent`, `CodeExplorerComponent`, and chat `Docs` / `Code` mode toggle | — | API & Testcontainers tests: unauthorized user denied on restricted repos/symbols/snapshots; **immutable citation test** opening an old `repo/path:Lx-Ly@commit` citation after the file was modified in a later commit AND after the file was deleted; Angular unit tests | **Flag (>5 files):** API endpoints + offline snapshot preview + chat `code` mode + Angular UI |
| **C6** | Synthetic multi-service sample repos, ADR & docs | `samples/repos/`, `docs/`, `README.md` | Synthetic sample repos (`order-service` C#, `billing-service` TS, `notification-worker` Python) + dev config; ADR `0012-track-b-software-knowledge-and-ast-indexing.md`; updated `docs/configuration.md`, `README.md` | — | `Hemou.Architecture.Tests` + `Hemou.Security.Tests` (repo ACL leak test) + CI green | Within budget (samples + docs) |

---

## 4. Domain design

| Aspect | M8 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `SoftwareKnowledge` (new bounded context — separate from `Knowledge` because code evolves by Git commit SHA + AST symbols rather than enterprise document revisions), `Retrieval` (adds `code` index profile projection) |
| **Aggregates & invariants** | **`Repository`** (`SoftwareKnowledge`): owns `Branch`, `LastSyncedCommitSha`, `AclFingerprint`, and repo-level `AccessControlList`; never exposes raw Git credentials in domain state or events.<br/>**`CodeUnit`** (`SoftwareKnowledge`): owns `SymbolDescriptor` value objects; `LineRange` invariant requires the start line to be at least 1 and never exceed the end line; strictly inherits `Repository.AccessControlList`. |
| **Value objects** | `RepoId`, `CodeUnitId`, `CommitSha`, `LineRange`, `SymbolKind`, `SymbolDescriptor` (`FullyQualifiedName`, `Signature`, `LineRange`, `DocComment`); Retrieval-owned `SourceIdentity` (context-neutral) and `CodeChunkLocator` (`repo/path:Lx-Ly@commit`). |
| **Domain & integration events** | Domain events: `RepositorySynced`, `RepositoryAclChanged`, `CodeUnitIndexed`, `CodeUnitRemoved`. Integration events: `CodeUnitIndexedV1`, `CodeUnitRemovedV1`, `RepositoryAclChangedV1` (`SoftwareKnowledge -> Retrieval`). |
| **Commands / Queries (Mediator)** | Commands: `SyncRepositoryCommand`. Queries (Dapper read side): `ListRepositoriesQuery`, `SearchCodeSymbolsQuery`, `GetCodeSnapshotSourceQuery`. |
| **Repositories (EF Core write)** | `IRepositoryStore`, `ICodeUnitRepository`. |
| **Context boundary rules** | `SoftwareKnowledge` stays completely independent of `Knowledge` entities and tables, and never writes to `Retrieval`'s `chunks` table directly—it passes context-neutral source identity and code locator payloads through Retrieval's public projection contract or outbox events. Enforced by `Hemou.Architecture.Tests` across all layers including Infrastructure. |

---

## 5. Workflow

### (a) M8 Runtime Flow

```mermaid
flowchart LR
    GIT[Git Remote / Local Repo] -->|Shallow Fetch + Commit Diff| CONN[GitRepositoryConnector]
    CONN -->|Respect .gitignore + Size Cap| AST{AST Parser}
    AST -->|.cs| ROS[RoslynCSharpAstParser]
    AST -->|.ts/.js/.py/.go| TS[TreeSitterAstParser]
    ROS & TS --> CU[CodeUnit + SymbolDescriptors + Repo ACL]
    CU --> DB[(code_repositories / code_units / code_symbols)]
    CU -->|CodeUnitIndexed Event| RET[Retrieval: code Index Profile]
    RET -->|simple FTS + Embedding + ACL| CH[(chunks: profile=code)]
    USER[Developer Query] --> SEARCH[Hybrid Code Search + Symbol Lookup]
    SEARCH --> CITE[Citation: repo · path:start-end · commit]
```

### (b) Delivery Workflow

```mermaid
flowchart LR
    T[Teacher explains concepts] --> L[Learner hands M8 spec to Implementing Agent]
    L --> B[Agent works on feature/m8-code-knowledge]
    B --> R[Review session]
    R --> F[Fixes applied]
    F --> PR[PR to develop]
    PR --> TAG[Release tag v0.9.0]
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Learns Git incremental diff ingestion, AST parsing (Roslyn + Tree-sitter), identifier-preserving `simple` FTS, and multi-profile retrieval; drives C1–C6 |
| **Teacher / Coordinator** | Explains why `SoftwareKnowledge` is a distinct bounded context from `Knowledge` and why code needs AST chunking; audits M8 deliverables |
| **Implementing agent** | Implements C1–C6 on `feature/m8-code-knowledge` with Roslyn/Tree-sitter unit tests and Testcontainers Git sync & ACL tests |
| **Reviewer** | Audits Git credential redaction, binary/size caps, repo ACL enforcement in SQL, and clean `SoftwareKnowledge` ↔ `Retrieval` separation |

---

## 6. Acceptance criteria

| AC ID | Given / When / Then | PRD IDs | Verification |
| :--- | :--- | :--- | :--- |
| **AC-M8-1** | **Given** a configured Git repository with `.gitignore` rules, binary assets, multiple commits, and malicious-repository test fixtures (hooks, smudge/clean filters, submodules, LFS pointers, oversized objects, escaping symlinks), **When** `SyncRepositoryCommand` runs initially and again after a commit modifying 1 file and deleting 1 file, **Then** Git runs in a controlled environment with hooks/filters/submodules/LFS/credential helpers disabled and global/system config ignored, blob-filtered partial fetch (or bounded fallback) respects size/object/download/disk/file-count quotas and deadlines, committed blobs are read without a checkout where possible, ignored/binary/malicious entries are safely neutralized, only changed/deleted files are re-processed, and deleted files are removed from `code_units`, `code_symbols`, and `chunks`. | `FR-DEV-1` | Integration (Testcontainers + local bare Git repo — security) |
| **AC-M8-2** | **Given** C#, TypeScript, JavaScript, Python, and Go source files in the sample repos, plus mixed index profiles (`docs` and `code` configured with different embedding models and dimensions), **When** parsed by `RoslynCSharpAstParser` and `TreeSitter.DotNet` 1.3.0 (passing both maintenance-review and `win-x64`/`linux-x64` execution gates, or pinned isolated Tree-sitter CLI fallback — never degraded lexer/line chunking) and indexed into `Retrieval`, **Then** classes, interfaces, methods, functions, signatures, doc comments, and exact line ranges are extracted, indexed with the simple full-text configuration, and both documents and queries embed per profile with strict dimension isolation. | `FR-DEV-2`, `FR-RET-4` | Unit (`win-x64` & `linux-x64`), integration (Testcontainers) |
| **AC-M8-3** | **Given** a developer selecting the explicit **`code`** mode/profile in chat or querying `/api/code/symbols`, **When** a citation in exact format `repo/path:Lx-Ly@commit` is returned and opened both **after the file is modified in a later commit** and **after the file is deleted**, **Then** previews resolve by repo, path, and commit from the offline-retained snapshot and display the exact historical lines without error. | `FR-DEV-2`, `FR-CHAT-2` | API, integration (Testcontainers), demo |
| **AC-M8-4** | **Given** a restricted repository and a user whose access is later revoked on an **unchanged commit** (ACL-only change), **When** ACL sync runs and the unauthorized user queries chat (`code` mode), `/api/code/repositories`, `/api/code/symbols`, or `/api/code/snapshots/...`, **Then** the ACL change propagates across repository listings, code units, symbols, chunks, and previews with **0 re-embedding calls**, zero restricted data leaks, and `Hemou.Architecture.Tests` verifies `SoftwareKnowledge` stays independent of `Knowledge` entities/tables. | `FR-DEV-1`, `QA-2`, `NFR-MAINT-1` | Security tests, architecture tests |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Executing Git hooks, smudge/clean filters, submodules, LFS, or inherited host Git config | Remote code execution or credential theft when syncing an untrusted repository | Run Git in a strictly controlled environment with hooks, filters, automatic submodules/LFS, and credential/external helpers disabled, ignoring global/system config, and reading committed blobs without a checkout where possible |
| Embedding Git personal access tokens in `remote_url` persisted to `code_repositories` | Secret leaked into Postgres, API responses, and audit logs | Store only credential-free HTTPS URLs; resolve tokens at sync time from `IConfiguration` / user-secrets via `CredentialSecretName` |
| Using English Postgres FTS (`english`) for code chunks | Stemmer mangles camelCase/snake_case identifiers (`GetOrdersAsync`) | Configure the `code` index profile with the simple full-text configuration plus a trigram index on fully qualified symbol names |
| Executing or compiling untrusted repo code during analysis | Remote code execution via malicious MSBuild targets or scripts | Use syntax-only Roslyn parsing and Tree-sitter syntax parsing—never invoke builds, package installs, or scripts on ingested repos |
| Unbounded Git clones or missing ACL-only change detection | Disk/time exhaustion on large repos, or stale ACLs persisting when no new commit arrives | Use blob-filtered partial fetch (with bounded fallback) under strict repo/object/download/disk/file-count quotas and deadlines; detect ACL-only changes separately from commits and propagate without re-embedding |

---

## 8. Demo script and portfolio artifacts

- **Demo script:**
  1. Trigger sync of the 3 synthetic sample repos (`order-service`, `billing-service`, `notification-worker`) from Admin UI or API.
  2. Search symbols in **Code Explorer** for a C# endpoint and a TypeScript handler → view line-numbered source preview.
  3. Ask Hemou in chat: *"Where is order validation implemented?"* → inspect citation with `repo · path:L14-L42 · commit`.
  4. Commit a change to a sample repo and re-sync → show incremental sync only re-indexed the 1 modified file.
- **Portfolio artifacts:**
  - Screenshots of Code Explorer and code citation card.
  - Synthetic `samples/repos/` fixtures, `docs/adr/0012-track-b-software-knowledge-and-ast-indexing.md`, updated `README.md`.

---

## 9. Risks and open questions

- **Resolved design decisions:**
  - **Tree-sitter bindings (`TreeSitter.DotNet` 1.3.0, MIT):** `win-x64` and `linux-x64` native libraries for TypeScript, JavaScript, Python, and Go have been verified. Two gates apply before implementation: (1) a maintenance review and (2) execution tests on both `win-x64` and `linux-x64`. Fallback if a gate fails is a pinned, isolated Tree-sitter CLI host that preserves full AST semantics. Lexer/line chunking is an explicitly **DEGRADED** mode and never passes the AST acceptance criteria. C# continues using Roslyn.
  - **Chat routing boundary:** M8 adds an explicit user-selected `code` mode/profile in chat; automatic multi-profile routing remains in M9.

---

## 10. Effort estimate

- **Estimated effort:** 24–32 hours (~3–4 weeks at 6–10 hours/week).
- **Expected file count:** ~30–38 production files (`SoftwareKnowledge` domain/app/infra, Git connector, Roslyn & Tree-sitter parsers, `code` profile, Angular code explorer) and ~16–20 test files.

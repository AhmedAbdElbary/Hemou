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
  - `FR-RET-4`: activates the second index profile, `code`, with `simple` FTS configuration (preserving exact identifiers like `ApprovalRequest` or `FindByIdAsync` without English stemming) and code-appropriate chunk limits.
  - `FR-CHAT-2`: extends citations with `repo`, `branch`, `commit_sha`, `file_path`, `symbol_name`, and `start_line–end_line`.
- **Explicitly out of scope:**
  - OpenAPI / AsyncAPI / Protobuf contract indexing and `IQueryRouter` cross-index routing (M9)
  - Service dependency graph, GraphRAG, and impact/blast-radius explorer UI (M10)
  - Live Git webhook push triggers (scheduled/manual incremental sync by commit SHA in M8)

---

## 2. Entry criteria and dependencies

| Dependency | Requirement |
| :--- | :--- |
| Earlier milestones | M7 (`v0.8.0`) merged on `develop`: full multi-profile `Retrieval`, `FormatRegistry`, Keycloak RBAC/ACLs, audit outbox, hardened API |
| AST parsers (permissive OSS) | `Microsoft.CodeAnalysis.CSharp` (Roslyn, MIT) for C#; Tree-sitter bindings (MIT) for TypeScript, JavaScript, Python, and Go |
| Git client | Permissively licensed Git library (`LibGit2Sharp`, MIT) or bounded `git` CLI wrapper with token redaction and shallow clone support |
| Synthetic multi-repo fixture | Sample multi-service synthetic Git repositories committed under `samples/repos/` (e.g. `order-service` in C#, `billing-service` in TypeScript, `notification-worker` in Python) so M8–M10 are 100% reproducible |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 + DDD rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Database migrations for `SoftwareKnowledge` repositories, code units & symbols | `src/Hemou.Infrastructure/Persistence/Migrations/` | DbUp migrations adding tables: `code_repositories` (id, name, remote_url, branch, last_synced_commit_sha, allowed_principals, updated_at), `code_units` (id, repository_id, relative_path, language, file_hash, commit_sha, line_count, allowed_principals; unique `(repository_id, relative_path)`), `code_symbols` (id, code_unit_id, repository_id, kind, fully_qualified_name, signature, doc_comment, start_line, end_line, allowed_principals; GIN/trigram index on `fully_qualified_name`) | — | Testcontainers migration test verifying unique `(repository_id, relative_path)` and symbol indexes | Within budget (2 migration files) |
| **C2** | `SoftwareKnowledge` Domain aggregates & invariants (`FR-DEV-1`, `FR-DEV-2`) | `src/Hemou.Domain/SoftwareKnowledge/` | Domain aggregates: `Repository` (`RepoId`, `RemoteUrl`, `Branch`, `CommitSha`, `AccessControlList`; enforces valid sync state and ACL propagation to all child `CodeUnit`s), `CodeUnit` (`CodeUnitId`, `RepositoryId`, `RelativePath`, `Language`, `FileHash`, `SymbolDescriptor` VOs: `SymbolKind`, `FullyQualifiedName`, `Signature`, `LineRange`; enforces `LineRange.Start <= LineRange.End`); domain events (`RepositorySynced`, `CodeUnitIndexed`, `CodeUnitRemoved`); repository interfaces (`IRepositoryStore`, `ICodeUnitRepository`) | — | Domain unit tests for `Repository` sync invariants, `LineRange` validation, and ACL inheritance to `CodeUnit` | **Flag (>5 files):** two aggregates + VOs + domain events + repo interfaces |
| **C3** | Git repository connector with incremental SHA sync (`FR-DEV-1`) | `src/Hemou.Application/SoftwareKnowledge/`, `src/Hemou.Infrastructure/SoftwareKnowledge/Git/` | Application: `IGitSyncService` port, `SyncRepositoryCommand`, `ListRepositoriesQuery`; Infrastructure: `GitRepositoryConnector` (shallow clone/fetch into configured workspace directory, respects `.gitignore` + configured exclude globs + `MaxFileSizeBytes`, skips binaries, computes changed/deleted files via `git diff <last_sha>..<head_sha>` for incremental re-indexing, reconciles deleted files, redacts credentials from URLs/logs), `EfRepositoryStore` | `Hemou:CodeKnowledge:{WorkspaceRoot, MaxFileSizeBytes, ExcludeGlobs, DefaultCloneDepth, Repositories:[{Name, RemoteUrl, Branch, AllowedPrincipals, CredentialSecretName}]}` | Testcontainers + local bare Git repo integration test: initial sync indexes files, second commit re-indexes only modified files, deleted file removed cleanly, `.gitignore` respected | **Flag (>5 files / >200 lines):** Git connector + incremental diff + EF repo |
| **C4** | AST-aware code parsers & `code` index profile (`FR-DEV-2`, `FR-RET-4`) | `src/Hemou.Application/SoftwareKnowledge/`, `src/Hemou.Infrastructure/SoftwareKnowledge/Parsing/`, `src/Hemou.Infrastructure/Retrieval/` | Application: `IAstCodeParser` port, `CodeChunker`; Infrastructure: `RoslynCSharpAstParser` (classes, interfaces, records, methods, controllers/minimal API endpoints, XML doc comments), `TreeSitterAstParser` (TypeScript, JavaScript, Python, Go — functions, classes, exports, docstrings), `EfCodeUnitRepository`; `Retrieval` handler subscribing to `CodeUnitIndexed`/`CodeUnitRemoved` to atomically rebuild `code` profile `ChunkProjection` (embedding text: `repo · path · symbol signature · code body`, `fts_config = 'simple'`, `allowed_principals` copied onto every chunk) | `Hemou:Knowledge:IndexProfiles:code:{EmbeddingModel, EmbeddingDimensions, FullTextConfig ('simple'), Chunking:{TargetTokens, MaxTokens, OverlapTokens}}` | Unit tests for Roslyn & Tree-sitter symbol extraction (exact line ranges & signatures); Testcontainers test verifying `code` profile hybrid search finds exact symbol `FindByIdAsync` and honors repo ACLs | **Flag (>5 files / >200 lines):** Roslyn + Tree-sitter parsers + `code` profile projection |
| **C5** | Code search API, citations & Angular Code Explorer (`FR-DEV-2`, `FR-CHAT-2`) | `src/Hemou.Application/SoftwareKnowledge/`, `src/Hemou.Api/Endpoints/`, `web/src/app/features/code/` | Dapper read query `SearchCodeSymbolsQuery` (ACL pre-filtered in SQL); API endpoints: `GET /api/code/repositories`, `POST /api/code/repositories/{name}/sync` (`Admin`), `GET /api/code/symbols` (search by name/kind/repo, ACL-filtered), `GET /api/code/files/{codeUnitId}` (line-numbered source preview, ACL-checked); chat citation extension rendering code citations (`repo · path:L10-L42 · commit`); Angular `CodeCitationsComponent` & `CodeExplorerComponent` | — | API tests (unauthorized user cannot read restricted repo symbols or source); Angular unit tests | **Flag (>5 files):** API endpoints + Angular code citation & explorer UI |
| **C6** | Synthetic multi-service sample repos, ADR & docs | `samples/repos/`, `docs/`, `README.md` | Synthetic sample repos (`order-service` C#, `billing-service` TS, `notification-worker` Python) + dev config; ADR `0012-track-b-software-knowledge-and-ast-indexing.md`; updated `docs/configuration.md`, `README.md` | — | `Hemou.Architecture.Tests` + `Hemou.Security.Tests` (repo ACL leak test) + CI green | Within budget (samples + docs) |

---

## 4. Domain design

| Aspect | M8 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `SoftwareKnowledge` (new bounded context — separate from `Knowledge` because code evolves by Git commit SHA + AST symbols rather than enterprise document revisions), `Retrieval` (adds `code` index profile projection) |
| **Aggregates & invariants** | **`Repository`** (`SoftwareKnowledge`): owns `Branch`, `LastSyncedCommitSha`, and repo-level `AccessControlList`; never exposes raw Git credentials in domain state or events.<br/>**`CodeUnit`** (`SoftwareKnowledge`): owns `SymbolDescriptor` value objects; `LineRange` invariant (`Start >= 1 && Start <= End`); strictly inherits `Repository.AccessControlList`. |
| **Value objects** | `RepoId`, `CodeUnitId`, `CommitSha`, `LineRange`, `SymbolKind`, `SymbolDescriptor` (`FullyQualifiedName`, `Signature`, `LineRange`, `DocComment`). |
| **Domain & integration events** | Domain events: `RepositorySynced`, `CodeUnitIndexed`, `CodeUnitRemoved`. Integration events: `CodeUnitIndexed` / `CodeUnitRemoved` (`SoftwareKnowledge -> Retrieval`). |
| **Commands / Queries (Mediator)** | Commands: `SyncRepositoryCommand`. Queries (Dapper read side): `ListRepositoriesQuery`, `SearchCodeSymbolsQuery`, `GetCodeUnitSourceQuery`. |
| **Repositories (EF Core write)** | `IRepositoryStore`, `ICodeUnitRepository`. |
| **Context boundary rules** | `SoftwareKnowledge` never writes to `Retrieval`'s `chunks` table directly—`Retrieval` handles `CodeUnitIndexed`/`CodeUnitRemoved` to maintain the `code` `ChunkProjection`. `Knowledge` and `SoftwareKnowledge` remain decoupled. Enforced by `Hemou.Architecture.Tests`. |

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
| **AC-M8-1** | **Given** a configured Git repository with `.gitignore` rules, binary assets, and multiple commits, **When** `SyncRepositoryCommand` runs initially and again after a commit modifying 1 file and deleting 1 file, **Then** ignored/binary files are skipped, the second sync processes only the changed/deleted files using commit SHA diffing, and deleted files are removed from `code_units`, `code_symbols`, and `chunks`. | `FR-DEV-1` | Integration (Testcontainers + local bare Git repo) |
| **AC-M8-2** | **Given** C#, TypeScript, and Python source files in the sample repos, **When** parsed by `RoslynCSharpAstParser` and `TreeSitterAstParser`, **Then** classes, interfaces, methods, functions, signatures, doc comments, and exact `StartLine–EndLine` ranges are extracted and indexed into the `code` index profile with `fts_config = 'simple'`. | `FR-DEV-2`, `FR-RET-4` | Unit, integration (Testcontainers) |
| **AC-M8-3** | **Given** a developer querying for an exact method or symbol name in chat or `/api/code/symbols`, **When** the query runs against the `code` profile, **Then** results return exact symbol matches with clickable citations showing `repo`, `branch`, `commit_sha`, `file_path`, and `start_line–end_line`. | `FR-DEV-2`, `FR-CHAT-2` | API, integration (Testcontainers), demo |
| **AC-M8-4** | **Given** a restricted repository (`allowed_principals = ["group:platform-team"]`) and a user outside that group, **When** that user queries chat, `/api/code/symbols`, or `/api/code/files/{id}`, **Then** zero chunks, symbols, or source lines from the restricted repo are returned, and `Hemou.Architecture.Tests` passes. | `FR-DEV-1`, `QA-2`, `NFR-MAINT-1` | Security tests, architecture tests |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Embedding Git personal access tokens in `remote_url` persisted to `code_repositories` | Secret leaked into Postgres, API responses, and audit logs | Store only credential-free HTTPS URLs; resolve tokens at sync time from `IConfiguration` / user-secrets via `CredentialSecretName` |
| Using English Postgres FTS (`english`) for code chunks | Stemmer mangles camelCase/snake_case identifiers (`GetOrdersAsync`) | Configure `code` index profile with `FullTextConfig = "simple"` plus trigram index on `code_symbols.fully_qualified_name` |
| Executing or compiling untrusted repo code during analysis | Remote code execution via malicious MSBuild targets or scripts | Use syntax-only Roslyn `CSharpSyntaxTree.ParseText` and Tree-sitter syntax parsing—never invoke `dotnet build`, `npm install`, or MSBuild on ingested repos |
| Cloning full Git history of large monorepos | Disk and time exhaustion on local Docker | Default to shallow clone (`DefaultCloneDepth = 1` + incremental fetch) and enforce `MaxFileSizeBytes` + `ExcludeGlobs` (`node_modules/`, `bin/`, `obj/`, `dist/`) |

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

- **Tree-sitter native bindings on Windows & Linux CI:** Native Tree-sitter NuGet bindings must ship both `win-x64` and `linux-x64` runtimes so local Windows development and Linux CI/Docker containers work identically. Verify binding packaging in C4; if any language binding lacks a cross-platform package, fall back to a clean regex/lexer fallback for that language only and document it.

---

## 10. Effort estimate

- **Estimated effort:** 24–32 hours (~3–4 weeks at 6–10 hours/week).
- **Expected file count:** ~30–38 production files (`SoftwareKnowledge` domain/app/infra, Git connector, Roslyn & Tree-sitter parsers, `code` profile, Angular code explorer) and ~16–20 test files.

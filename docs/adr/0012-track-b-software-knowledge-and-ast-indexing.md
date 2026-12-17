# ADR 0012: Track B Software Knowledge, Bounded Git Ingestion, and AST Indexing

- **Status:** Accepted
- **Date:** 2026-12-01
- **Milestone:** M8 (`v0.9.0`)

## Context

Hemou Track B introduces software engineering knowledge (`FR-DEV-1`, `FR-DEV-2`, `FR-RET-4`, `FR-CHAT-2`): ingesting Git repositories incrementally by commit SHA, parsing multi-language source code into symbol-aware chunks and searchable symbol catalogs, and serving immutable commit-pinned citations (`repo/path:Lx-Ly@commit`) under repository-level ACLs.

## Decisions

### 1. Separate `SoftwareKnowledge` Bounded Context
- `SoftwareKnowledge` (`software_knowledge.*` schema) is modeled independently of `Knowledge` (`knowledge.*`) because source code evolves by Git commit SHA and AST symbol descriptors rather than enterprise document revisions (`Drawing`, `TechnicalSpecification`, `Certificate`).
- `SoftwareKnowledge` never writes directly to `retrieval.chunks` and never references `Knowledge` entities or tables; cross-context integration uses Retrieval's context-neutral source identity + code locator contracts and transactional outbox events (`CodeUnitIndexedV1`, `CodeUnitRemovedV1`, `RepositoryAclChangedV1`).

### 2. Hardened Bounded `git` CLI Over `LibGit2Sharp`
- `GitRepositoryConnector` invokes a bounded `git` CLI subprocess in a strictly controlled environment rather than embedding `LibGit2Sharp`:
  - Hooks (`core.hooksPath=/dev/null`), smudge/clean filters, automatic submodule/LFS processing, and credential/external helpers are disabled; global and system Git config are ignored (`GIT_CONFIG_GLOBAL`, `GIT_CONFIG_SYSTEM`).
  - Bare repositories and `git cat-file --batch` read committed blobs directly without a working-tree checkout.
  - Blob-filtered partial fetch (`--filter=blob:limit=...`) is used where supported, with a bounded fallback where unsupported, under strict quotas (`MaxRepoBytes`, `MaxObjectBytes`, `MaxDownloadBytes`, `MaxWorkspaceDiskBytes`, `MaxFileCount`, `MaxFileSizeBytes`) and `SyncTimeoutSeconds`.
  - Credential-free HTTPS/file URLs are persisted; tokens are resolved at sync time via `CredentialSecretName` and redacted from logs/responses.
  - The bare-repo cache directory is keyed by the collision-proof repository id (`{repositoryId:N}.git`), never by a sanitized repository name, and `remote.origin.url` is re-pinned to the configured remote before every fetch so a cache can never serve another repository's objects under the wrong ACL.

### 3. Syntax-Only AST Parsing (Roslyn + `TreeSitter.DotNet`)
- C# is parsed via `Microsoft.CodeAnalysis.CSharp` (Roslyn, MIT) in syntax-only mode—never compiling or executing untrusted repo targets/scripts.
- TypeScript, JavaScript, Python, and Go are parsed via `TreeSitter.DotNet` `1.3.0` (MIT, zero transitive dependencies), gated on maintenance review and execution tests on both `win-x64` and `linux-x64`.
- Fallback if a Tree-sitter native gate fails: a pinned, isolated Tree-sitter CLI host preserving full AST semantics. Lexer/line chunking is explicitly `DEGRADED` and never satisfies AST acceptance criteria.
- `CodeChunker` enforces `MaxTokens` as a hard cap: windows that still exceed the budget (e.g. a single very long line) are split into character segments so every emitted code chunk is `<= MaxTokens`.

### 4. `code` Index Profile, Isolation, and Offline Immutable Snapshots
- Retrieval activates a second index profile, `code`, configured with `FullTextConfig: "simple"` (preserving camelCase/snake_case identifiers without English stemming), trigram indexing on `fully_qualified_name`, and per-profile embedding model/dimensions (supporting distinct dimensions, e.g. `768` vs `docs` `1024`, with strict dimension isolation on both index and query).
- Source snapshots are stored in dedicated offline snapshot storage (`Hemou:CodeKnowledge:SnapshotRoot`, outside the `Knowledge` blob store) keyed by `(repository_id, commit_sha, relative_path)` so citations (`repo/path:Lx-Ly@commit`) remain inspectable even after later modifications or deletions.

### 5. ACL-Only Sync Without Re-Embedding & Explicit Chat `code` Mode
- `Repository` tracks `AclFingerprint` separately from `LastSyncedCommitSha`. When only `AllowedPrincipals` change on an unchanged commit, ACLs propagate across `code_repositories`, `code_units`, `code_symbols`, `retrieval.chunks`, and snapshot previews with **0 embedding calls**.
- ACL changes are ordered by a monotonic `acl_version` on `software_knowledge.code_repositories` (incremented on every ACL change) carried in both `CodeUnitIndexedV1` and `RepositoryAclChangedV1`. Retrieval keeps the latest applied `(acl_version, allowed_principals)` per repository in `retrieval.code_repository_acls` (no cross-schema FK): `RepositoryAclChangedV1` applies only when its version is `>=` the stored one, and a delayed/retried `CodeUnitIndexedV1` with an older version indexes chunks under the latest stored principals, so an out-of-order event can never restore a revoked principal.
- Chat (`POST /api/chat/stream`) adds an explicit user-selected `mode` (`"docs"` default | `"code"`). Automatic cross-index query routing (`IQueryRouter`) is deferred to M9.

## Consequences

- **Positive:** Untrusted Git repositories cannot execute hooks/filters or exhaust disk/CPU; code identifiers are searchable without stemming corruption; historical citations survive force-free deletions/edits; ACL revocations take effect immediately without re-embedding cost.
- **Negative / Trade-offs:** Requires `git` CLI on the API/worker host; separate snapshot storage increases disk usage relative to storing only hashes; users must explicitly toggle `Code` mode in chat until M9 query routing lands.

## Alternatives Considered

- **LibGit2Sharp:** Rejected due to native libgit2 binding maintenance and weaker partial-fetch/filter control compared to modern `git` CLI.
- **Single `Knowledge` context with a `Code` document type:** Rejected because commit-SHA diffs, symbol catalogs, and offline commit snapshots do not fit document revision lifecycles.
- **Lexer/regex chunking:** Rejected as primary strategy because it misses nested scopes, signatures, and doc comments; retained only as an explicit `DEGRADED` fallback.

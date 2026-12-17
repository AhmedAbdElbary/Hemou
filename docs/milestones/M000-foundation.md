# M0: Foundation (As-Built Record)

> **Status:** Complete and twice-reviewed on `develop` (`00c4601`). This document is a concise as-built record of Phase 0. Its project layout (`Hemou.Core` / `Hemou.Infrastructure` / `Hemou.Api`) **predates the DDD + Clean Architecture decision** (`docs/domain-model.md`) and is migrated to `Hemou.SharedKernel`, `Hemou.Domain`, `Hemou.Application`, `Hemou.Infrastructure`, and `Hemou.Api` in M1 Commit C0 with zero behavior change. Carry-over review items (L1–L7) are also tracked into M1.

---

## 1. Target

- **Goal and business value:** Establish a clean, runnable vertical slice of Hemou—a .NET 10 modular-monolith API streaming chat responses from local Ollama over SSE, an Angular standalone chat shell, and a Docker Compose local stack with PostgreSQL 17 + pgvector—proving end-to-end local AI execution before adding ingestion or retrieval.
- **User stories covered:** Foundation enabler (no end-user PRD story completed yet; unblocks US-1 through US-7).
- **Release tag:** `v0.1.0`
- **In-scope PRD requirement IDs:**

| PRD ID | Role in M0 | Status | Primary Owner / Remainder |
| :--- | :--- | :--- | :--- |
| `FR-CHAT-1` | SSE streaming (`delta`, `done`, `error`) | Done (base) | **M0** (extended in M3 `citation`, M4 `tool_call`, M5 `approval_required`) |
| `NFR-MAINT-1` | Bounded-context layout, one type per `.cs` file | Done (base) | **M0** (enforced in all milestones; ADRs added from M1) |
| `NFR-CFG-1` | Validated typed options with `ValidateOnStart` | Partial | **M1** (`docs/configuration.md` created in M1) |
| `NFR-SEC-1` | ProblemDetails without internal details, strict CORS, input length limit | Partial | **M7** (OWASP ASVS L2 baseline & security headers in M7) |
| `PG-5` | Release versioning plan (`v0.1.0`) | Partial | **M1** (early M0 commits non-conventional; CHANGELOG, `v0.1.0` tag at `00c4601`, and GitHub Release handled in M1) |
| `QA-5` | Branching/release process defined | Partial | **M1** (M0 merged directly via cherry-pick/ours merge; M1 is first milestone delivered via PR to `develop`) |
- **Out of scope:**
  - Document storage, blob store, parsing, chunking, or embeddings persistence (M1)
  - Document classification or metadata extraction (M2)
  - Retrieval, vector search, or citations (M3)
  - Authentication, authorization, or Keycloak (M4)
  - Carry-over hardening items L1–L7 from Phase 0 reviews (assigned to M1)

---

## 2. Entry criteria and dependencies

| Dependency | As-Built State |
| :--- | :--- |
| Solution & SDK | .NET 10 SDK; `Hemou.slnx` with `Hemou.Core`, `Hemou.Infrastructure`, `Hemou.Api` |
| Frontend runtime | Node.js + Angular standalone app in `web/` |
| Local containers | Docker Compose with PostgreSQL 17 + `pgvector` `0.8.7` and Ollama `0.40.18`, driven by `.env` |
| Local models | Chat: `llama3.2:3b`; Embeddings: `qwen3-embedding:0.6b` (1024 dimensions); `num_ctx` 4096; CPU-only (~4.8 GB Docker RAM) |
| Repository | `AhmedAbdElbary/Hemou`, `develop` branch at `00c4601` |

---

## 3. Procedure

As-built commits already merged on `develop` (summarized by logical delivery slice):

| Slice | Purpose | Areas / Projects Touched | Key Contracts / Types (As-Built) | Config Keys | Tests Included |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **C1 (As-Built)** | Solution scaffold & Core seams | `Hemou.slnx`, `src/Hemou.Core/` | `IKnowledgeSourceConnector`, `KnowledgeDocument`, `SourceLocator`, `KnowledgeSourceKind`, `IndexProfile`, `ChatRequest`, `ChatStreamEvent` | — | Build verification |
| **C2 (As-Built)** | AI provider registration & health/chat API | `src/Hemou.Infrastructure/Ai/`, `src/Hemou.Api/` | `AiProviderOptions`, `AiServiceRegistration`, `ChatSettings`, `CorsSettings`; endpoints `POST /api/chat/stream`, `GET /api/health/ai`; ProblemDetails error handling | `Hemou:Ai`, `Hemou:Chat`, `Hemou:Cors` | Manual / `.http` verification |
| **C3 (As-Built)** | Local Docker Compose stack | `docker-compose.yml`, `.env.example` | Postgres 17 + pgvector 0.8.7, Ollama 0.40.18 services | `.env` `HEMOU_*` variables | Compose startup & health check |
| **C4 (As-Built)** | Angular streaming chat shell | `web/src/app/core/chat/`, `web/src/app/features/chat/` | `ChatStreamService`, `SseParser`, `ChatStreamEvent`, `ChatStreamHttpError`, `ChatMessage`, `ChatComponent` (fetch SSE, Stop button, ProblemDetails error bubbles) | `web/src/environments/*` | Angular unit tests (`sse-parser.spec.ts`, `chat.component.spec.ts`, `app.spec.ts`) |

*Size flag:* As-built baseline predates the 5-file / 200-line commit threshold; future milestones enforce it per commit.

---

## 4. Domain design

> **Pre-DDD baseline note:** M0 was implemented before the DDD + Clean Architecture decision. Existing seams in `Hemou.Core` are migrated in M1 Commit C0 without changing runtime behavior:

| M0 Type (`Hemou.Core`) | Target Layer & Context (M1 C0) | DDD Role |
| :--- | :--- | :--- |
| `SourceLocator`, `KnowledgeSourceKind` | `Hemou.Domain/Knowledge` | Value Objects |
| `KnowledgeDocument` | `Hemou.Application/Knowledge` (connector output DTO; `Document` aggregate arrives in M1 C7, not C0) | Application Contract |
| `IKnowledgeSourceConnector` | `Hemou.Application/Knowledge` | Application Port |
| `IndexProfile` | `Hemou.Domain/Retrieval` | Value Object |
| `ChatRequest`, `ChatStreamEvent` | `Hemou.Application/Conversation` | Application Contracts (Command / Stream DTO) |

---

## 5. Workflow

### (a) As-Built Runtime Flow

```mermaid
sequenceDiagram
    actor User
    participant UI as Angular Chat Shell (web/)
    participant API as Hemou.Api (.NET 10)
    participant AI as Hemou.Infrastructure (Ollama)

    User->>UI: Enter prompt & send
    UI->>API: POST /api/chat/stream (fetch SSE)
    API->>API: Validate ChatRequest & CORS
    API->>AI: Stream chat completion (llama3.2:3b)
    loop Token stream
        AI-->>API: Text chunk
        API-->>UI: SSE event: delta
        UI-->>User: Render incremental text
    end
    alt Normal completion
        API-->>UI: SSE event: done
    else Upstream / validation failure
        API-->>UI: ProblemDetails or SSE event: error
        UI-->>User: Render error bubble
    end
```

### (b) Delivery Workflow

```mermaid
flowchart LR
    T[Teacher explains concepts] --> L[Learner hands spec to Implementing Agent]
    L --> B[Agent works on feature/m0-foundation]
    B --> R[Review session x2]
    R --> F[Fixes applied]
    F --> PR[PR to develop]
    PR --> TAG[Release tag v0.1.0]
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Approves scope, runs local Docker/Ollama stack, triggers reviews and merges |
| **Teacher / Coordinator** | Explains architecture concepts, writes/audits specs, tracks carry-over items |
| **Implementing agent** | Builds backend, frontend, and compose files on feature branch following PRD section 11 |
| **Reviewer** | Audits security, config validation, ProblemDetails hygiene, and SSE edge cases |

---

## 6. Acceptance criteria

Status reflects actual as-built verification on `develop` (`00c4601`):

| AC ID | Given / When / Then | PRD IDs | Verification | Status |
| :--- | :--- | :--- | :--- | :---: |
| **AC-M0-1** | **Given** `docker compose up` is running with `qwen3-embedding:0.6b` pulled, **When** `GET /api/health/ai` is called, **Then** the API runs one embedding call against the configured embedding provider, validates the returned vector dimension against the configured 1024, and returns HTTP 200 (or ProblemDetails on failure). | `NFR-SEC-1`, `NFR-CFG-1` | API / manual | Verified |
| **AC-M0-2** | **Given** a valid prompt in the Angular chat shell, **When** the user submits it, **Then** `POST /api/chat/stream` streams `delta` events and terminates with `done`, and the user can abort mid-stream via the Stop button. | `FR-CHAT-1` | Manual / Angular unit | Verified |
| **AC-M0-3** | **Given** invalid input or an upstream AI failure, **When** an endpoint responds, **Then** it returns RFC 7807 ProblemDetails (or an SSE `error` event) without leaking stack traces, and the UI displays an error bubble. | `FR-CHAT-1`, `NFR-SEC-1` | API / Angular unit | Verified |
| **AC-M0-4** | **Given** invalid or missing `Hemou:Ai`, `Hemou:Chat`, or `Hemou:Cors` options, **When** `Hemou.Api` starts, **Then** startup fails immediately via `ValidateOnStart`. | `NFR-CFG-1` | Manual | Verified |
| **AC-M0-5** | **Given** the solution structure in `Hemou.slnx`, **When** dependencies are inspected, **Then** `Hemou.Core` has zero vendor SDK references and every `.cs` file defines one type. | `NFR-MAINT-1` | Manual / review | Verified |
| **AC-M0-6** | **Given** the Phase 0 branch history on `develop` (`00c4601`), **When** release hygiene is checked, **Then** no secrets are committed; however, early commits predate conventional commits, M0 was merged directly rather than via PR, and CHANGELOG + `v0.1.0` tag/release remain pending for M1. | `PG-5`, `QA-5` | Manual / review | Partial |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Exposing internal AI endpoint URL in health/error payloads | Leaks internal network topology (flagged as L2) | Never include internal URLs in responses; fixed in M1 (L2) |
| Accepting empty embedding vectors as healthy | Silent broken ingestion downstream (flagged as L1) | Validate non-empty embedding result on `/api/health/ai` → 503; fixed in M1 (L1) |
| Treating an SSE stream that closes without `done`/`error` as success | Truncated answers appear complete (flagged as L3) | Treat premature EOF as stream error in Angular client; fixed in M1 (L3) |
| Leaving `.env` variables defaulted or blank in Compose | Silent misconfiguration (flagged as L4) | Fail fast on missing `${HEMOU_*}` variables; fixed in M1 (L4) |
| Relying on `crypto.randomUUID` over non-HTTPS non-localhost origins | Frontend runtime error on LAN HTTP access | Document HTTPS/localhost requirement in README (L7) |

---

## 8. Demo script and portfolio artifacts

- **Demo script (verified):**
  1. Start Postgres and Ollama via Docker Compose with `.env` populated.
  2. Pull `llama3.2:3b` and `qwen3-embedding:0.6b`.
  3. Run `Hemou.Api` and Angular dev server (`web/`).
  4. Call `GET /api/health/ai` → verify healthy response.
  5. Send a chat message in the UI → watch streamed tokens, test Stop button, and verify error bubble when Ollama is stopped.
- **Portfolio artifacts:** Baseline solution and Docker Compose committed; full README quick start (`L7`), architecture diagram, and screenshots are delivered in M1 (`PG-1`, `PG-2`).

---

## 9. Risks and open questions

- **Carry-over items from Phase 0 reviews (L1–L7):** All seven items are explicitly scheduled into M1 Commit C1.
- **Local RAM ceiling (~4.8 GB Docker RAM, CPU-only):** Ollama memory tuning (`L5`) is required in M1 so chat and embedding models coexist reliably without OOM.

---

## 10. Effort estimate

- **Actual / baseline effort:** ~12–16 hours (completed).
- **File footprint (as-built):** ~19 backend `.cs` / config files, ~15 Angular source/spec files, 3 repo root config/compose files.

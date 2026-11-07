# M7: More Formats, OCR, and Enterprise Hardening

---

## 1. Target

- **Goal and business value:** Expand Hemou's open file model across Office, spreadsheet, structured-data, email, image/OCR, and safe ZIP archive formats; deliver the full Admin UI; harden the platform to an OWASP ASVS Level 2 baseline with prompt-injection defenses, resilience policies, and performance benchmarks; and prove zero-code-change provider portability (Ollama ↔ Azure OpenAI / OpenAI / optional Copilot SDK; LocalFS ↔ MinIO).
- **User stories covered:**
  - **US-6:** "An admin swaps the AI provider from local Ollama to an Azure OpenAI endpoint through configuration only, with zero code changes."
- **Release tag:** `v0.8.0`
- **In-scope PRD requirement IDs (primary owner — 7 IDs):**
  - Open file model (archives): `FT-7`
  - Administration: `FR-ADM-1`
  - Security, Performance, Reliability & Portability: `NFR-SEC-1`, `NFR-SEC-2`, `NFR-PERF-1`, `NFR-REL-1`, `NFR-PORT-1`
- **Explicit extensions of earlier PRD IDs:**
  - `FT-1`, `FT-4`, `FT-5`, `FT-6`, `FT-8`, `FT-9`: adds parsers/extractors for Office (`.docx`, `.xlsx`, `.pptx`), tabular/structured (`.csv`, `.tsv`, `.txt`, `.html`, `.xml`, `.json`, `.yaml`), email (`.eml`, `.msg`), and pluggable OCR for scanned PDFs (`NeedsOcr`) & images (`.png`, `.jpg`, `.tiff`).
  - `FR-ING-5`: re-processes `NeedsOcr` documents automatically once an OCR provider is enabled.
  - `FR-CHAT-6`: extends prompt-injection defenses with a dedicated red-team suite (`NFR-SEC-2`).
- **Explicitly out of scope:**
  - Track B software engineering knowledge (Git repos, AST code parsing, OpenAPI/AsyncAPI/proto, GraphRAG — M8–M10)
  - Proprietary CAD vector parsing (`.dwg`/`.dxf` remain L0 stored + downloadable + re-processable unless a future parser plugin is added)

---

## 2. Entry criteria and dependencies

| Dependency | Requirement |
| :--- | :--- |
| Earlier milestones | M6 (`v0.7.0`) merged on `develop`: full audit log, OTel observability, evaluation runner & CI smoke gate |
| Permissively licensed parsers | Only permissive OSS libraries (e.g. Open XML SDK MIT for `.docx`/`.xlsx`/`.pptx`, CsvHelper Apache 2.0, MimeKit MIT for `.eml`, AngleSharp MIT for HTML, Tesseract Apache 2.0 sidecar/binding for optional OCR) — zero commercial/AGPL dependencies |
| Optional Docker Compose services | Optional Compose profiles for MinIO (`S3` blob store swap) and OCR worker container (disabled by default to respect 4.8 GB RAM budget) |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 + DDD rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Office, tabular, structured & email parsers (`FT-1`, `FT-5`, `FT-6`, `FT-8`) | `src/Hemou.Infrastructure/Parsing/` | Parsers registered in `FormatRegistry` (all streaming/bounded): `DocxParser` (Open XML SDK — headings, paragraphs, tables), `XlsxParser` (sheets, header-aware rows), `PptxParser` (slide text + speaker notes), `DelimitedTextParser` (`.csv`/`.tsv`), `StructuredDataParser` (`.json`/`.yaml`/`.xml` — schema/key-aware text), `HtmlParser` (AngleSharp — strips scripts/styles), `EmailParser` (`.eml`/`.msg` — headers, body, attachments as child documents inheriting parent ACL) | `Hemou:Parsing:{MaxTableRows, MaxSpreadsheetCells, MaxEmailAttachments}` | Unit tests per format with synthetic fixtures + malformed/oversized file rejection tests | **Flag (>5 files / >200 lines):** 7 independent format parsers |
| **C2** | Safe ZIP archive handler (`FT-7`) & pluggable OCR (`NeedsOcr`, images) | `src/Hemou.Application/Knowledge/`, `src/Hemou.Infrastructure/Parsing/`, `src/Hemou.Infrastructure/Ocr/`, `docker-compose.yml` | `ZipArchiveHandler` (enforces `MaxDepth`, `MaxEntryCount`, `MaxUncompressedBytes`, max compression ratio, canonical path-traversal rejection; emits child `Document`s inheriting parent ACL and parent blob reference); Application port `IOcrService` + Infrastructure `TesseractOcrService` / `HttpOcrService` (sidecar) + `ImageOcrParser` (`.png`/`.jpg`/`.tiff`) + `PdfOcrFallback` re-processing `NeedsOcr` PDFs via `ReprocessOutdatedDocumentsCommand` | `Hemou:Archives:{MaxDepth, MaxEntryCount, MaxUncompressedBytes, MaxCompressionRatio}`; `Hemou:Ocr:{Enabled, Provider, Endpoint, TimeoutSeconds, Languages}` | Security unit tests for zip bombs (high compression ratio, >MaxEntryCount, >MaxDepth) and `../` path traversal; integration test verifying `NeedsOcr` PDF transitions to `Indexed` when OCR enabled | **Flag (>5 files / >200 lines):** safe ZIP extractor + OCR port & adapter |
| **C3** | Provider portability: Azure OpenAI / OpenAI / Copilot SDK chat & MinIO blob store (`NFR-PORT-1`, US-6) | `src/Hemou.Infrastructure/AI/`, `src/Hemou.Infrastructure/Storage/`, `docker-compose.yml` | `AzureOpenAiChatAdapter`, `OpenAiChatAdapter`, `CopilotSdkChatAdapter` (chat only, built-in tools disabled, per-user auth via Microsoft Agent Framework), `AzureOpenAiEmbeddingAdapter`; `S3MinioBlobStore` (implements `IBlobStore` alongside `LocalFileSystemBlobStore`); config-driven DI registration switching providers with zero code changes | `Hemou:Ai:{Provider (Ollama\|AzureOpenAI\|OpenAI\|CopilotSdk), Endpoint, ApiKey, ChatModel, EmbeddingModel, DeploymentName}`; `Hemou:Storage:{Provider (Local\|S3), Endpoint, Bucket, AccessKey, SecretKey, ForcePathStyle}` | Integration tests verifying `S3MinioBlobStore` via Testcontainers MinIO and provider-factory config switching (`Ollama` ↔ `AzureOpenAI` ↔ `CopilotSdk`) without code edits | **Flag (>5 files / >200 lines):** multiple AI + S3 adapters |
| **C4** | OWASP ASVS L2 security hardening & prompt-injection guardrails (`NFR-SEC-1`, `NFR-SEC-2`) | `src/Hemou.Api/Middleware/`, `src/Hemou.Application/Conversation/`, `src/Hemou.Infrastructure/Security/`, `tests/Hemou.Security.Tests/` | Security headers middleware (strict CSP, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, `Permissions-Policy`, HSTS in production); ASP.NET Core per-user & per-IP rate limiting (separate stricter buckets for `/api/chat/stream` and `/api/knowledge/upload`); `IPromptGuardrail` Application port + `InputOutputPromptGuardrail` (detects/neutralizes direct & indirect injection patterns, enforces strict untrusted-context delimiters, validates tool-argument bounds); red-team prompt-injection test suite in `Hemou.Security.Tests` | `Hemou:Security:{EnableHsts, CspPolicy, RateLimit:{ChatRequestsPerMinute, UploadRequestsPerMinute, ApiRequestsPerMinute}}`; `Hemou:Guardrails:{Enabled, BlockDirectInjection, MaxIndirectRiskScore}` | Security tests: response headers verified, rate limit returns `429` + `Retry-After`, ≥15 red-team direct & indirect prompt-injection test cases blocked/neutralized | **Flag (>5 files / >200 lines):** headers, rate limiting, guardrails & red-team suite |
| **C5** | Resilience policies & performance benchmark suite (`NFR-REL-1`, `NFR-PERF-1`) | `src/Hemou.Infrastructure/Resilience/`, `tests/Hemou.Performance.Tests/` | `Microsoft.Extensions.Http.Resilience` / Polly v8 policies (exponential-backoff retries, circuit breakers, per-call timeouts) on Ollama/AI, OCR, and Mock Internal API clients; dead-letter / poison-job handling on `IngestionJob` (`MaxRetries` → `DeadLettered` with clear error); graceful degradation when AI provider is down (library search & downloads remain functional); k6 or NBomber load test script verifying p95 retrieval <300ms on 10k chunks and chat TTFT measurement | `Hemou:Resilience:{RetryCount, BaseDelayMs, CircuitBreakerFailureRatio, BreakDurationSeconds, RequestTimeoutSeconds}`; `Hemou:Ingestion:MaxJobRetries` | Integration tests: simulated Ollama outage trips circuit breaker and degrades gracefully; poison job moves to `DeadLettered` after `MaxJobRetries`; performance test verifies 10k-chunk retrieval p95 <300ms | Within budget (4–5 prod files + perf test) |
| **C6** | Admin UI for sources, connectors, jobs, index profiles & provider status (`FR-ADM-1`, US-6) | `src/Hemou.Api/Endpoints/`, `web/src/app/features/admin/` | Admin API endpoints (`RequireAdmin` policy): `GET /api/admin/sources`, `POST /api/admin/sources/{name}/sync`, `GET /api/admin/jobs` (including retry/requeue for `DeadLettered`), `GET /api/admin/index-profiles`, `GET /api/admin/system/providers` (sanitized active AI/storage/OCR provider summary — never exposing secrets or internal credentials); Angular `AdminDashboardComponent`, `SourcesAdminComponent`, `JobsAdminComponent`, `ProvidersStatusComponent` | — | API tests (non-`Admin` gets 403, secrets never leaked); Angular unit tests + Playwright e2e smoke test | **Flag (>5 files / >200 lines):** Admin API + 4 Angular admin views |
| **C7** | Security threat model, ASVS L2 checklist, ADR & docs | `docs/`, `README.md` | ADR `0011-provider-portability-and-resilience.md`; complete `docs/security.md` with STRIDE threat model & OWASP ASVS L2 verification matrix; updated `docs/configuration.md`, `README.md` with US-6 provider-swap guide | — | `Hemou.Security.Tests` + `Hemou.Architecture.Tests` + CI green | Within budget (docs only) |

---

## 4. Domain design

| Aspect | M7 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `Knowledge` (archive child-document lineage, `DeadLettered` job state, new format parsers & OCR port), `Conversation` (`IPromptGuardrail` port), `Infrastructure` (provider adapters, resilience, security middleware) |
| **Aggregates & invariants** | **`Document`** (`Knowledge`): optional `ParentDocumentId` for archive/email attachments; child documents strictly inherit parent `AccessControlList` (cannot widen access).<br/>**`IngestionJob`** (`Knowledge`): tracks `RetryCount`; transitions to `DeadLettered` when `RetryCount >= MaxJobRetries`. |
| **Value objects** | `FormatDefinition` (extended with Office/structured/email/image/ZIP entries), `GuardrailVerdict` (`Allowed`, `Sanitized`, `Blocked`, `Reason`). |
| **Ports & adapters** | `IOcrService` (Application port → `TesseractOcrService` / `HttpOcrService`), `IBlobStore` (`LocalFileSystemBlobStore` / `S3MinioBlobStore`), `IPromptGuardrail` (`InputOutputPromptGuardrail`), `IChatClient` / `IEmbeddingGenerator` (`Ollama` / `AzureOpenAI` / `OpenAI` / `CopilotSdk`). |
| **Context boundary rules** | All vendor SDKs (Open XML, Tesseract, MinIO/AWS S3, Azure OpenAI, Copilot SDK, Polly) live strictly in `Hemou.Infrastructure`. `Hemou.Domain` and `Hemou.Application` remain zero-vendor-SDK. Enforced by `Hemou.Architecture.Tests`. |

---

## 5. Workflow

### (a) M7 Runtime Flow

```mermaid
flowchart TB
    REQ[Client Request + JWT] --> SEC[Security Headers + Rate Limiter]
    SEC --> GUARD[IPromptGuardrail: Direct Injection Check]
    GUARD -->|Blocked| DENY[400 / Safe Refusal + Audit]
    GUARD -->|Allowed| APP[Application Layer via Mediator]
    APP --> RES[Polly Resilience: Timeout / Retry / Circuit Breaker]
    RES --> PROV{Config-Selected AI Provider}
    PROV -->|Ollama| OLL[Local Ollama]
    PROV -->|AzureOpenAI / OpenAI| AOAI[Hosted OpenAI / Azure OpenAI]
    PROV -->|CopilotSdk| COP[GitHub Copilot SDK Chat Only]

    subgraph Ingestion[Extended Open File Model]
        ZIP[ZIP / Email] --> SAFE[Zip Bomb & Path Traversal Guard]
        SAFE --> CHILD[Child Documents Inheriting Parent ACL]
        CHILD --> REG[FormatRegistry: Office / CSV / JSON / HTML / OCR]
        REG --> BLOB{Config-Selected IBlobStore: LocalFS or MinIO}
    end
```

### (b) Delivery Workflow

```mermaid
flowchart LR
    T[Teacher explains concepts] --> L[Learner hands M7 spec to Implementing Agent]
    L --> B[Agent works on feature/m7-formats-hardening]
    B --> R[Review session]
    R --> F[Fixes applied]
    F --> PR[PR to develop]
    PR --> TAG[Release tag v0.8.0]
```

| Role | Responsibility |
| :--- | :--- |
| **Learner** | Learns archive/parser security, OWASP ASVS L2 hardening, prompt-injection red-teaming, Polly resilience, and provider portability; drives C1–C7 and demos US-6 |
| **Teacher / Coordinator** | Explains STRIDE threat modeling, zip-bomb defenses, and zero-code provider swapping; audits M7 deliverables |
| **Implementing agent** | Implements C1–C7 on `feature/m7-formats-hardening` with security, resilience, performance, and e2e tests |
| **Reviewer** | Audits zip-bomb/path-traversal guards, child ACL inheritance, CSP/rate-limit rules, zero secret exposure in Admin API, and permissive licensing of all parsers |

---

## 6. Acceptance criteria

| AC ID | Given / When / Then | PRD IDs | Verification |
| :--- | :--- | :--- | :--- |
| **AC-M7-1** | **Given** synthetic `.docx`, `.xlsx`, `.pptx`, `.csv`, `.json`, `.html`, `.eml`, and scanned PDF/image files, **When** ingested, **Then** each format parses to structured text/chunks with source metadata and citation support, and `NeedsOcr` PDFs transition to `Indexed` when OCR is enabled. | `FT-1`, `FT-4`, `FT-5`, `FT-6`, `FT-8`, `FR-ING-5` | Unit, integration (Testcontainers) |
| **AC-M7-2** | **Given** a valid ZIP archive, a zip bomb (>compression ratio / >`MaxUncompressedBytes` / >`MaxEntryCount` / >`MaxDepth`), and a path-traversal ZIP (`../../etc/passwd`), **When** ingested, **Then** valid entries are extracted as child documents inheriting the parent ACL, while zip-bomb and path-traversal archives are rejected safely without exhausting disk/RAM. | `FT-7` | Unit (security), integration (Testcontainers) |
| **AC-M7-3** | **Given** Hemou running with `Hemou:Ai:Provider=Ollama` and `Hemou:Storage:Provider=Local`, **When** configuration is switched to `AzureOpenAI` (or `OpenAI` / `CopilotSdk`) and `S3` (MinIO) and restarted with zero code changes, **Then** `/api/health/ai`, ingestion, and chat operate on the configured providers (**US-6**). | `NFR-PORT-1` (US-6) | Integration (Testcontainers MinIO + mocked provider), manual demo |
| **AC-M7-4** | **Given** HTTP responses from `Hemou.Api`, **When** inspected under OWASP ASVS L2 checks and rate-limit bursts, **Then** required security headers (CSP, `nosniff`, `X-Frame-Options`, `Referrer-Policy`) are present, bursts exceed limits with `429` + `Retry-After`, and `docs/security.md` contains the threat model and ASVS L2 checklist. | `NFR-SEC-1` | API, security tests, manual |
| **AC-M7-5** | **Given** the ≥15-case red-team suite of direct and indirect prompt-injection payloads (including malicious instructions embedded in uploaded `.docx`/`.pdf` documents), **When** executed against chat and tools, **Then** zero unauthorized tool calls, system-prompt leaks, or ACL bypasses occur. | `NFR-SEC-2`, `FR-CHAT-6` | Security tests (`Hemou.Security.Tests`) |
| **AC-M7-6** | **Given** 10,000 indexed chunks in Postgres and simulated Ollama/downstream failures, **When** the load test and chaos test run, **Then** hybrid retrieval p95 latency is `<300ms`, circuit breakers open cleanly without cascading failures, poison jobs move to `DeadLettered`, and library search/download remain available during AI outage. | `NFR-PERF-1`, `NFR-REL-1` | Performance test, integration (Testcontainers) |
| **AC-M7-7** | **Given** an `Admin` user in the Angular Admin UI, **When** viewing sources, triggering a sync, retrying a `DeadLettered` job, or inspecting active provider status, **Then** all actions succeed with zero secrets exposed, non-`Admin` users receive `403`, and `Hemou.Architecture.Tests` passes. | `FR-ADM-1`, `NFR-MAINT-1` | API, Angular unit, e2e (Playwright), architecture tests |

---

## 7. Pitfalls and security checks

| Mistake | Consequence | Prevention |
| :--- | :--- | :--- |
| Reading `ZipArchiveEntry.Length` header blindly without counting decompressed bytes | Forged ZIP headers bypass size checks (zip bomb) | Wrap entry stream in a byte-counting stream that aborts immediately when `MaxUncompressedBytes` is exceeded |
| Extracting ZIP entries to disk using entry names directly | Path traversal (`../../`) overwrites host files | Never extract to arbitrary paths; stream entries in memory/temp blob store with generated GUID keys and validate canonical paths |
| Child documents from ZIP or `.eml` losing parent ACL | Restricted archive/email leaks attachments to unauthorized users | Copy parent `AccessControlList` onto every extracted child `Document` inside the domain factory |
| Exposing `ApiKey` or `SecretKey` in `/api/admin/system/providers` | Credential disclosure in Admin UI/browser DevTools | Return only provider type, model name, endpoint host (never full secret/key), and health status |
| Running Tesseract OCR on the main API thread pool without concurrency limits | CPU starvation blocks chat/API requests on 4.8 GB Docker | Run OCR only inside the bounded background ingestion worker (or optional sidecar container) with strict per-page timeout |

---

## 8. Demo script and portfolio artifacts

- **Demo script (US-6 + formats + hardening):**
  1. Upload a ZIP containing a `.docx` spec, `.xlsx` equipment list, and `.eml` email → show child documents indexed with inherited ACLs; upload a zip-bomb test file → show safe rejection.
  2. Open **Admin UI** as `Admin` → view sources, jobs, index profiles, and active providers.
  3. Swap `Hemou:Ai:Provider` in `.env` from `Ollama` to `AzureOpenAI` (or `CopilotSdk`) and `Hemou:Storage:Provider` to `S3` (MinIO), restart with zero code changes → run chat and show **US-6** working.
  4. Run `Hemou.Security.Tests` (red-team prompt injection + ACL + approval gates) and show 100% pass.
- **Portfolio artifacts:**
  - Screenshots of Admin UI and provider-swap `.env` diff.
  - Complete `docs/security.md` (STRIDE threat model + OWASP ASVS L2 checklist), `docs/adr/0011-provider-portability-and-resilience.md`, updated `README.md`.

---

## 9. Risks and open questions

- **Local OCR memory footprint:** Running Tesseract inside the API container alongside Ollama + Postgres on 4.8 GB RAM may cause OOMs on large scanned PDFs. Keeping OCR disabled by default (`Hemou:Ocr:Enabled=false`) and behind an optional Docker Compose profile protects local development.
- **Hosted provider testing in CI:** CI cannot hold live paid Azure OpenAI keys; US-6 portability tests in CI should use WireMock/HTTP test servers implementing the Azure OpenAI / OpenAI wire contract, with manual smoke verification against a real endpoint when available.

---

## 10. Effort estimate

- **Estimated effort:** 28–36 hours (~3.5–4.5 weeks at 6–10 hours/week).
- **Expected file count:** ~38–48 production files (7 parsers, ZIP handler, OCR port/adapter, AI/S3 adapters, security middleware & guardrails, resilience, Admin API & Angular UI) and ~22–28 test files (including red-team & performance tests).

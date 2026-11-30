# M7: More Formats, OCR, and Enterprise Hardening

---

## 1. Target

- **Goal and business value:** Expand Hemou's open file model across Office, spreadsheet, structured-data, email, image/OCR, and safe ZIP archive formats inside isolated, resource-limited parsing workers; deliver the Admin UI for managing formats, document types/field schemas, templates, index profiles, AI providers/models, and settings; harden the platform to a pinned OWASP ASVS Level 2 baseline with prompt-injection defenses, ACL-aware bounded caching, resilience policies, and PRD-target performance benchmarks; and prove zero-code-change provider portability (Ollama ↔ Azure OpenAI / OpenAI / optional Copilot SDK; LocalFS ↔ S3-compatible SeaweedFS) plus full disconnected local-stack operation.
- **User stories covered:**
  - **US-6:** "An admin adds a new document type or file format through configuration and re-processes existing files without code changes." *(Provider swapping traces to `NFR-PORT-1`.)*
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
| Optional Docker Compose services | Optional Compose profiles for **SeaweedFS** (Apache-2.0, S3-compatible — replacing AGPLv3 MinIO) and an isolated OCR worker container (disabled by default to respect the 4.8 GB Docker RAM budget; concurrency 1, offline language data with verified licenses) |

---

## 3. Procedure

Ordered implementation steps grouped into small, reviewable commits (PRD section 11 + DDD rules apply throughout).

| Commit | Purpose | Areas / Projects Touched | New Contracts / Types (Names & Responsibilities) | Configuration Keys | Tests to Add | Size Flag |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **C1** | Isolated parsing workers & Office, tabular, structured & email parsers (`FT-1`, `FT-5`, `FT-6`, `FT-8`) | `src/Hemou.Infrastructure/Parsing/`, `src/Hemou.ParseWorker/` | Isolated, resource-limited parsing worker (separate process or container with hard CPU/memory/time limits, bounded temp storage, **no network resolution**, **no content execution**); parsers registered in `FormatRegistry` enforcing **cumulative expansion budgets** for compressed Office XML content: `DocxParser` (Open XML SDK — headings, paragraphs, tables), `XlsxParser` (sheets, header-aware rows), `PptxParser` (slide text + speaker notes), `DelimitedTextParser` (`.csv`/`.tsv`), `StructuredDataParser` (`.json`/`.yaml`/`.xml`), `HtmlParser` (AngleSharp — strips scripts/styles), `EmailParser` (`.eml`/`.msg` — headers, body, attachments as child documents inheriting parent ACL) | `Hemou:Parsing:{MaxTableRows, MaxSpreadsheetCells, MaxEmailAttachments, MaxExpandedOfficeBytes, WorkerCpuLimit, WorkerMemoryMb, WorkerTimeoutSeconds, TempStorageQuotaMb}` | Unit tests per format with synthetic fixtures + malformed/oversized/compressed-Office-bomb rejection tests; **isolation test proving killing a parsing worker never takes the API down** | **Flag (>5 files / >200 lines):** isolated worker host + 7 format parsers |
| **C2** | Safe ZIP archive handler (`FT-7`) & optional isolated OCR worker (`NeedsOcr`, images) | `src/Hemou.Application/Knowledge/`, `src/Hemou.Infrastructure/Parsing/`, `src/Hemou.Infrastructure/Ocr/`, `docker-compose.yml` | `ZipArchiveHandler` (runs inside isolated worker; enforces `MaxDepth`, `MaxEntryCount`, cumulative `MaxUncompressedBytes`, max compression ratio, canonical path-traversal rejection; emits child `Document`s inheriting parent ACL and parent blob reference); optional OCR Docker Compose profile (**disabled by default**): isolated OCR worker with **concurrency 1**, per-page and per-document deadlines, pixel and page limits, and offline language data with verified permissive licenses; Application port `IOcrService` + `HttpOcrService` + `ImageOcrParser` (`.png`/`.jpg`/`.tiff`) + `PdfOcrFallback` (with OCR off, documents stay `NeedsOcr`; turning OCR on re-processes stored originals via `ReprocessOutdatedDocumentsCommand`) | `Hemou:Archives:{MaxDepth, MaxEntryCount, MaxUncompressedBytes, MaxCompressionRatio}`; `Hemou:Ocr:{Enabled (default false), Provider, Endpoint, Concurrency (1), PerPageTimeoutSeconds, PerDocumentTimeoutSeconds, MaxPixels, MaxPages, Languages}` | Security unit tests for zip bombs (cumulative expansion budget, ratio, entry count, depth) and `../` path traversal; integration test verifying documents stay `NeedsOcr` when OCR is disabled and transition to `Indexed` by re-processing stored originals when OCR is enabled | **Flag (>5 files / >200 lines):** safe ZIP extractor + isolated OCR worker profile |
| **C3** | Provider portability verification: Azure OpenAI / OpenAI / Copilot SDK chat & S3-compatible SeaweedFS (`NFR-PORT-1`) | `src/Hemou.Infrastructure/AI/`, `docker-compose.yml`, `tests/Hemou.IntegrationTests/` | `AzureOpenAiChatAdapter`, `OpenAiChatAdapter`, `CopilotSdkChatAdapter` (chat only, built-in tools disabled, per-user auth via Microsoft Agent Framework), `AzureOpenAiEmbeddingAdapter`; **reuses M1's existing `S3BlobStore` adapter and `Hemou:BlobStore` configuration** (no new storage adapter or config namespace — adds SeaweedFS Apache-2.0 Compose profile and portability verification only); swapping the chat provider NEVER changes the embedding space | `Hemou:Ai:{Provider (Ollama\|AzureOpenAI\|OpenAI\|CopilotSdk), Endpoint, ApiKey, ChatModel, EmbeddingModel, DeploymentName}`; reuses `Hemou:BlobStore:*` | WireMock-style local HTTP fake tests for OpenAI & Azure OpenAI (streaming, usage, tool calls, errors, timeouts, dimension mismatch); SDK-level fake tests for Copilot SDK; Testcontainers **SeaweedFS** portability test on M1's `S3BlobStore`; **disconnected full local-stack test** (preloaded artifacts, mandated models, CPU only, `num_ctx 4096`, zero hosted credentials, peak memory measured against 16 GB machine) | **Flag (>5 files / >200 lines):** AI provider adapters + WireMock/SDK fakes + SeaweedFS & disconnected-stack tests |
| **C4** | Pinned OWASP ASVS L2 security hardening & prompt-injection guardrails (`NFR-SEC-1`, `NFR-SEC-2`) | `src/Hemou.Api/Middleware/`, `src/Hemou.Application/Conversation/`, `src/Hemou.Infrastructure/Security/`, `tests/Hemou.Security.Tests/` | Security headers middleware (strict CSP, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, `Permissions-Policy`, HSTS in production); ASP.NET Core per-user & per-IP rate limiting (separate stricter buckets for `/api/chat/stream` and `/api/ingestion/uploads`); `IPromptGuardrail` Application port + `InputOutputPromptGuardrail`; red-team prompt-injection test suite in `Hemou.Security.Tests`; pinned **OWASP ASVS 4.0.3 Level 2** applicability matrix mapping every applicable application-level control to evidence and automated tests (referencing inherited M0–M6 evidence) | `Hemou:Security:{EnableHsts, CspPolicy, RateLimit:{ChatRequestsPerMinute, UploadRequestsPerMinute, ApiRequestsPerMinute}}`; `Hemou:Guardrails:{Enabled, BlockDirectInjection, MaxIndirectRiskScore}` | Security tests: response headers, rate-limit `429` + `Retry-After`, ≥15 red-team direct & indirect prompt-injection cases, every applicable ASVS 4.0.3 L2 control mapped to passing test/evidence | **Flag (>5 files / >200 lines):** headers, rate limiting, guardrails & red-team/ASVS suite |
| **C5** | Resilience, ACL-aware bounded caching & PRD-target performance benchmarks (`NFR-REL-1`, `NFR-PERF-1`) | `src/Hemou.Infrastructure/Resilience/`, `src/Hemou.Infrastructure/Caching/`, `tests/Hemou.Performance.Tests/` | Polly v8 resilience policies (retries, circuit breakers, timeouts); dead-letter / poison-job handling on `IngestionJob`; **graceful degradation during embedding-provider outage** (authorized keyword-only FTS retrieval continues working without generating any vectors); **bounded caching** (embedding cache keyed by model + profile + text hash; optional retrieval cache whose key includes **authorization scope + index/profile/model versions**, invalidated on ACL revocation); performance benchmark harness measuring actual PRD targets (stating hardware, dataset, concurrency, warm-up, and sampling): search p95 **<500 ms at 100k chunks** excluding LLM (reporting DB-only and end-to-end separately), ingestion **≥50 pages/min on CPU** excluding OCR, and CPU TTFT **p95 <8 s** | `Hemou:Resilience:{RetryCount, BaseDelayMs, CircuitBreakerFailureRatio, BreakDurationSeconds, RequestTimeoutSeconds}`; `Hemou:Caching:{EmbeddingCacheMaxEntries, RetrievalCacheEnabled, RetrievalCacheTtlSeconds}`; `Hemou:Ingestion:MaxJobRetries` | Integration tests: embedding-provider outage still serves authorized keyword-only retrieval with 0 vector calls; poison job moves to `DeadLettered`; ACL revocation invalidates retrieval cache immediately (0 stale leaks); PRD-target benchmark suite (100k chunks search p95, ≥50 pages/min ingestion, CPU TTFT p95) | **Flag (>5 files / >200 lines):** resilience + ACL-aware cache + PRD benchmark suite |
| **C6** | Admin UI & API for full configuration management (`FR-ADM-1`, US-6) | `src/Hemou.Application/Admin/`, `src/Hemou.Infrastructure/Admin/`, `src/Hemou.Api/Endpoints/`, `web/src/app/features/admin/` | Admin management flows (`RequireAdmin` policy) with schema validation, Postgres persistence, and `AdminChangeAuditedV1` outbox audit events for: **sources & connectors**, **jobs & dead-letter retry**, **file formats (`FormatRegistry`)**, **document types & field schemas**, **extraction/review templates**, **index profiles**, **AI providers/models** (never exposing secrets/API keys), and **system settings**; plus re-processing trigger for **US-6**; Angular `AdminDashboardComponent`, `SourcesAdminComponent`, `JobsAdminComponent`, `FormatsAndTypesAdminComponent`, `ProfilesAndProvidersAdminComponent`, `SettingsAdminComponent` | — | API tests (non-`Admin` → `403`, invalid format/type/profile config rejected, valid updates persisted and audited via `AdminChangeAuditedV1`, zero secrets exposed); Angular unit tests + Playwright e2e smoke test for **US-6** (add new document type/format via Admin config & re-process existing files) | **Flag (>5 files / >200 lines):** full Admin management API + Angular Admin UI |
| **C7** | Security threat model, pinned ASVS 4.0.3 L2 applicability matrix, ADR & docs | `docs/`, `README.md` | ADR `0011-provider-portability-and-resilience.md`; complete `docs/security.md` with STRIDE threat model & **pinned OWASP ASVS 4.0.3 Level 2 applicability matrix** (referencing inherited M0–M6 evidence + M7 tests); updated `docs/configuration.md`, `README.md` | — | `Hemou.Security.Tests` + `Hemou.Architecture.Tests` + CI green | Within budget (docs only) |

---

## 4. Domain design

| Aspect | M7 Design (see `docs/domain-model.md`) |
| :--- | :--- |
| **Contexts touched** | `Knowledge` (archive child-document lineage, `DeadLettered` job state, new format parsers & OCR port), `Conversation` (`IPromptGuardrail` port), `Infrastructure` (provider adapters, resilience, security middleware) |
| **Aggregates & invariants** | **`Document`** (`Knowledge`): optional `ParentDocumentId` for archive/email attachments; child documents strictly inherit parent `AccessControlList` (cannot widen access).<br/>**`IngestionJob`** (`Knowledge`): tracks `RetryCount`; transitions to `DeadLettered` when `RetryCount >= MaxJobRetries`. |
| **Value objects** | `FormatDefinition` (extended with Office/structured/email/image/ZIP entries), `GuardrailVerdict` (`Allowed`, `Sanitized`, `Blocked`, `Reason`). |
| **Ports & adapters** | `IOcrService` (Application port → isolated `HttpOcrService` worker), `IBlobStore` (reuses M1's `LocalFileSystemBlobStore` / `S3BlobStore` with SeaweedFS), `IPromptGuardrail` (`InputOutputPromptGuardrail`), `IChatClient` / `IEmbeddingGenerator` (`Ollama` / `AzureOpenAI` / `OpenAI` / `CopilotSdk`). |
| **Context boundary rules** | All vendor SDKs (Open XML, Tesseract/OCR worker, AWS S3 SDK, Azure OpenAI, Copilot SDK, Polly) live strictly in `Hemou.Infrastructure`. `Hemou.Domain` and `Hemou.Application` remain zero-vendor-SDK. Enforced by `Hemou.Architecture.Tests`. |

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
        REG --> BLOB{M1 IBlobStore: LocalFS or S3-Compatible SeaweedFS}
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
| **AC-M7-1** | **Given** synthetic `.docx`, `.xlsx`, `.pptx`, `.csv`, `.json`, `.html`, `.eml`, and scanned PDF/image files processed by isolated resource-limited parsing workers (hard CPU/memory/time limits, bounded temp storage, no network resolution, no content execution, cumulative expansion budgets for compressed Office XML), **When** ingested (including a test killing the parsing worker mid-job and toggling the optional concurrency-1 OCR worker profile), **Then** killing a worker never takes the API down, valid formats parse with source metadata/citations, with OCR off scanned PDFs stay `NeedsOcr`, and turning OCR on re-processes stored originals to `Indexed` within per-page/per-document/pixel/page limits. | `FT-1`, `FT-4`, `FT-5`, `FT-6`, `FT-8`, `FR-ING-5` | Unit, integration (Testcontainers + worker-kill test) |
| **AC-M7-2** | **Given** a valid ZIP archive, a zip bomb (cumulative expansion budget / compression ratio / `MaxEntryCount` / `MaxDepth`), a compressed Office XML bomb, and a path-traversal ZIP (`../../etc/passwd`), **When** ingested inside the isolated worker, **Then** valid entries are extracted as child documents inheriting the parent ACL, while bomb and path-traversal archives are rejected safely without exhausting disk/RAM. | `FT-7` | Unit (security), integration (Testcontainers) |
| **AC-M7-3** | **Given** Hemou's AI adapters (tested via WireMock-style local HTTP fakes for OpenAI/Azure OpenAI covering streaming, usage, tool calls, errors, timeouts, and dimension mismatch, plus an SDK-level fake for Copilot SDK), M1's existing `S3BlobStore` tested against **SeaweedFS** (Apache-2.0) via `Hemou:BlobStore`, and a **disconnected full local stack** (preloaded artifacts, mandated models, CPU only, `num_ctx 4096`, zero hosted credentials), **When** providers are switched via configuration with zero code changes and the disconnected local stack runs, **Then** chat provider swaps never alter the embedding space, `S3BlobStore` passes portability verification on SeaweedFS, and the disconnected local stack completes end-to-end while peak memory stays within the 16 GB host budget. | `NFR-PORT-1` | Integration (Testcontainers SeaweedFS + WireMock/SDK fakes + disconnected local-stack test) |
| **AC-M7-4** | **Given** HTTP responses from `Hemou.Api` and the pinned **OWASP ASVS 4.0.3 Level 2** applicability matrix, **When** inspected under security header checks, rate-limit bursts, and ASVS control verification (including inherited M0–M6 evidence), **Then** required headers (CSP, `nosniff`, `X-Frame-Options`, `Referrer-Policy`) are present, bursts return `429` + `Retry-After`, and every applicable application-level ASVS control has linked evidence and a passing test. | `NFR-SEC-1` | API, security tests, manual |
| **AC-M7-5** | **Given** the ≥15-case red-team suite of direct and indirect prompt-injection payloads (including malicious instructions embedded in uploaded `.docx`/`.pdf` documents), **When** executed against chat and tools, **Then** zero unauthorized tool calls, system-prompt leaks, or ACL bypasses occur. | `NFR-SEC-2`, `FR-CHAT-6` | Security tests (`Hemou.Security.Tests`) |
| **AC-M7-6** | **Given** 100,000 indexed chunks in Postgres (benchmark stating hardware, dataset, concurrency, warm-up, and sampling), bounded ACL-aware caching, and simulated **embedding-provider outage** / poison jobs, **When** the benchmark and resilience tests run, **Then** search p95 excluding LLM is **<500 ms** (DB-only and end-to-end reported separately), CPU ingestion excluding OCR is **≥50 pages/min**, CPU TTFT p95 is **<8 s**, during an embedding-provider outage authorized **keyword-only retrieval** keeps working with 0 vector calls, poison jobs move to `DeadLettered`, and ACL revocation invalidates cached retrieval results immediately. | `NFR-PERF-1`, `NFR-REL-1` | Performance benchmark, integration (Testcontainers) |
| **AC-M7-7** | **Given** an `Admin` user in the Angular Admin UI managing sources, jobs, **file formats**, **document types & field schemas**, **templates**, **index profiles**, **AI providers/models**, and **settings**, **When** adding a new document type or format via configuration and triggering re-processing (**US-6**), **Then** each management flow validates input, persists changes, emits `AdminChangeAuditedV1` to the audit log, exposes zero secrets/API keys, denies non-`Admin` users with `403`, re-processes existing files without code changes, and `Hemou.Architecture.Tests` passes. | `FR-ADM-1`, `NFR-MAINT-1` (US-6) | API, Angular unit, e2e (Playwright), architecture tests |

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
  1. Upload a ZIP containing a `.docx` spec, `.xlsx` equipment list, and `.eml` email → show child documents indexed with inherited ACLs; upload a zip-bomb test file → show safe rejection inside the isolated worker.
  2. Open **Admin UI** as `Admin` → add a new document type / format configuration and trigger re-processing of existing files (**US-6**) → verify `AdminChangeAuditedV1` in Audit Viewer.
  3. Swap `Hemou:Ai:Provider` in `.env` from `Ollama` to a WireMock/Azure OpenAI endpoint (keeping embedding space intact) and `Hemou:BlobStore:Provider` to `S3` (**SeaweedFS**), restart with zero code changes → run chat and verify `NFR-PORT-1`.
  4. Run `Hemou.Security.Tests` (red-team prompt injection + ACL + approval gates) and show 100% pass.
- **Portfolio artifacts:**
  - Screenshots of Admin UI (US-6 config & re-process) and provider-swap `.env` diff.
  - Complete `docs/security.md` (STRIDE threat model + pinned OWASP ASVS 4.0.3 L2 applicability matrix), `docs/adr/0011-provider-portability-and-resilience.md`, updated `README.md`.

---

## 9. Risks and open questions

- **Resolved design decisions:**
  - **S3-compatible storage license:** Replaced AGPLv3 MinIO with **SeaweedFS** (Apache-2.0, S3-compatible) across Compose and Testcontainers; reuses M1's `S3BlobStore` and `Hemou:BlobStore` configuration.
  - **Hosted provider testing in CI:** Use WireMock-style local HTTP fakes for OpenAI and Azure OpenAI (streaming, usage, tool calls, errors, timeouts, dimension mismatch) and an SDK-level fake for the Copilot SDK; live hosted-provider tests are optional and never an acceptance dependency.
  - **Local OCR memory footprint:** Optional Compose profile disabled by default (`Hemou:Ocr:Enabled=false`), isolated worker with concurrency 1, per-page/per-document deadlines, pixel/page limits, and offline language data with verified licenses.

---

## 10. Effort estimate

- **Estimated effort:** 28–36 hours (~3.5–4.5 weeks at 6–10 hours/week).
- **Expected file count:** ~38–48 production files (7 parsers, ZIP handler, OCR port/adapter, AI/S3 adapters, security middleware & guardrails, resilience, Admin API & Angular UI) and ~22–28 test files (including red-team & performance tests).

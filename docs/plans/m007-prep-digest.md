# M7 Prep Digest — More Formats, OCR & Enterprise Hardening (`v0.8.0`)

**Spec:** `docs/milestones/M007-more-formats-hardening.md` | **Domain Model:** `docs/domain-model.md`
**Branch:** `feature/m7-formats-hardening` (branched from verified M6 HEAD)
**Primary PRD IDs (7):** `FT-7`, `FR-ADM-1`, `NFR-SEC-1`, `NFR-SEC-2`, `NFR-PERF-1`, `NFR-REL-1`, `NFR-PORT-1`
**Extensions:** `FT-1`, `FT-4`..`FT-6`, `FT-8`, `FT-9` (Office/tabular/structured/email/OCR), `FR-ING-5`, `FR-CHAT-6`
**User Stories:** **US-6** (Admin adds format/doc type via config & re-processes existing files without code changes)
**Audit Depth:** **Deep** (security, licensing, isolation, performance critical)

---

## 1. Recommended 3-Phase Split (≤4 Opus Turns)

| Phase | Spec Commits | Scope & Core Deliverables | Key Gate Checks |
| :---: | :---: | :--- | :--- |
| **Phase A** | **C1, C2** | Isolated, resource-limited parsing worker (`src/Hemou.ParseWorker/`, hard CPU/RAM/time limits, bounded temp storage, zero network resolution, zero content execution); 7 permissive-licensed parsers (`Docx`, `Xlsx`, `Pptx` via Open XML SDK MIT; `Csv`/`Tsv` via CsvHelper Apache-2.0; `Json`/`Yaml`/`Xml`; `Html` via AngleSharp MIT; `Eml`/`Msg` via MimeKit MIT) enforcing cumulative compressed-Office expansion budgets; `ZipArchiveHandler` (depth, entry count, cumulative bytes, ratio, path-traversal guard; child docs inherit parent ACL); optional disabled-by-default OCR Compose profile (isolated worker, concurrency 1, per-page/per-doc deadlines, pixel/page limits, offline Tesseract Apache-2.0 data) | `dotnet build -warnaserror`, `Hemou.Architecture.Tests`, worker-kill isolation test (API stays up), zip-bomb & Office-XML-bomb & `../` security tests, OCR off→`NeedsOcr` / on→reprocess→`Indexed` test, permissive license verification |
| **Phase B** | **C3, C4, C5** | Provider portability: `AzureOpenAi`, `OpenAi`, `CopilotSdk` (chat-only, built-in tools disabled, per-user auth) adapters tested with local WireMock-style HTTP fakes & SDK fake; **reuse M1's `S3BlobStore` + `Hemou:BlobStore`** verified on Testcontainers **SeaweedFS** (Apache-2.0 — NEVER MinIO); disconnected full local-stack test within 16 GB host budget; OWASP ASVS 4.0.3 L2 headers, rate limiting (`429` + `Retry-After`), `IPromptGuardrail`, ≥15 red-team prompt-injection tests; Polly v8 resilience, `DeadLettered` poison jobs, **embedding-outage keyword-only retrieval fallback**, bounded ACL-aware caching (invalidated on ACL revocation); PRD performance benchmark (100k chunks search p95 <500 ms DB-only & E2E, CPU ingestion ≥50 pages/min, CPU TTFT p95 <8 s) | Full `dotnet test`, `Hemou.Security.Tests` (ASVS 4.0.3 L2 + ≥15 red-team), WireMock/SeaweedFS/disconnected tests, embedding-outage + cache-invalidation tests, PRD benchmark report |
| **Phase C** | **C6, C7 + assumptions** | Full `Admin` API & Angular Admin UI (`FR-ADM-1`: sources, jobs/dead-letter, formats, doc types & field schemas, templates, index profiles, AI providers/models [zero secrets exposed], settings + US-6 reprocess trigger, each emitting `AdminChangeAuditedV1`); Playwright **US-6** e2e smoke test; `docs/security.md` (STRIDE + pinned OWASP ASVS 4.0.3 L2 applicability matrix), ADR `0011`, `docs/assumptions-and-decisions.md` | `ng lint/test/build`, Admin 403/secret-redaction tests, Playwright US-6 smoke test |

---

## 2. Critical Pitfalls & Non-Negotiables (Opus Risk Checklist)

1. **Permissive licenses strictly enforced:** SeaweedFS (Apache-2.0), Open XML SDK (MIT), CsvHelper (Apache-2.0), MimeKit (MIT), AngleSharp (MIT), Tesseract (Apache-2.0). ZERO AGPL/commercial packages.
2. **Reuse M1 `S3BlobStore`:** Do NOT create a duplicate S3 adapter or config namespace.
3. **Real isolation & kill test:** Killing `Hemou.ParseWorker` mid-job must NOT crash `Hemou.Api`.
4. **ACL-aware cache invalidation:** Retrieval cache keys MUST include authorization scope + index/profile/model version and invalidate immediately on ACL revocation.
5. **Real PRD targets:** Measure 100k-chunk search p95 (<500 ms), ≥50 pages/min CPU ingestion, and <8 s CPU TTFT (no downgraded 10k shortcut).

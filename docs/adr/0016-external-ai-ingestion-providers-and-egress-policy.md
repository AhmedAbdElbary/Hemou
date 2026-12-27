# ADR 0016: External AI Ingestion Providers, Secret References, and Egress Policy

- **Status:** Accepted
- **Date:** 2026-12-02
- **Milestone:** M12 (`v1.1.0`)

## Context

Hemou previously bound a single global `Hemou:Ai` configuration for all chat and ingestion workloads, with `admin_ai_providers` stored in metadata but not consumed at runtime. Organizations deploying Hemou need to route **ingestion stages** (embedding, extraction/classification LLM fallback, and OCR) per index profile to external API-key providers (OpenAI, Azure OpenAI, OpenAI-compatible endpoints, or external HTTP OCR services) while keeping:
1. Local offline Ollama as the first-class default when no external provider is bound or when external egress is disallowed.
2. Strict data-classification and opt-in egress controls so sensitive documents never leave the boundary.
3. Zero plaintext API keys in PostgreSQL, API responses, ProblemDetails, logs, traces, or outbox audit events.
4. Defense against SSRF, DNS rebinding, and redirect-to-metadata attacks when calling admin-configured endpoints.

## Decisions

### 1. Source Data Classification and Default-Deny Egress (D1)
- `hemou_meta.admin_sources` adds `data_classification` (`Public` | `Internal` | `Confidential` | `Restricted`, default `Internal`), `allow_external_ai_egress` (boolean, default `false`), and `pii_redaction_before_external` (boolean, default `true`).
- Documents inherit their source's `DataClassification` and egress policy; per-document overrides are out of scope.
- `ExternalAiEgressPolicy` permits external AI egress **only** when `allow_external_ai_egress = true` **and** `data_classification` is `Public` or `Internal`. Setting `allowExternalAiEgress = true` on `Confidential` or `Restricted` sources is rejected (`400 admin.egress_not_allowed_for_classification`) in both the API and the Admin UI.

### 2. Reference-Only Secret Resolution (D2)
- `ISecretResolver` (`SecretReferenceResolver`) resolves `env:NAME` and `file:NAME` (rooted under `Hemou:Secrets:Directory` with path-traversal rejection) into a `RedactedSecret` value type (`ToString()` returns `"***"`).
- Missing or invalid secret references fail closed via `SecretResolutionException`, exposing only the reference scheme and never the secret value.
- Database columns (`secret_ref`) and API handlers/DTOs enforce reference-only syntax (`^(env|file):[A-Za-z0-9_.\-/]{1,120}$` without `..`), rejecting raw `sk-`/`Bearer` values. Plaintext keys never appear in PostgreSQL, API DTOs, ProblemDetails, logs, OpenTelemetry spans (`SensitiveDataScrubbingProcessor` / `SensitiveLogScrubbingProcessor`), or outbox events.
- Legacy `Hemou:Ai:ApiKey` remains supported for backward compatibility, with `ProductionConfigStartupValidator` logging a warning if set outside `Development`.

### 3. Per-Stage Ingestion Routing, Denied-Egress Fallback, and Dimension Guard (D3, D4)
- `hemou_meta.admin_index_profiles` adds nullable `embedding_provider_id`, `extraction_provider_id`, and `ocr_provider_id` foreign keys (`ON DELETE RESTRICT`) to `hemou_meta.admin_ai_providers`.
- `IngestionAiProviderRouter` routes **ingestion stages only** (`Embedding`, `Extraction`, `Ocr`) through `RoutedEmbeddingGenerator`, `RoutedChatClient`, and `RoutedOcrService` backed by per-provider Polly v8 resilience pipelines (retry with jitter, circuit breaker, and token/request rate limiting).
- Chat/RAG answering (`D4`) remains unchanged on the global chat provider.
- **Verified local destination:** a global client is *verified local* only when its provider kind is `Ollama` (embedding/chat; the effective chat provider follows `AiServiceRegistration`) or `TesseractHttp` (OCR) **and** its endpoint is `http(s)` without userinfo whose host is `localhost`, a loopback IP, or listed in `Hemou:ExternalAi:TrustedLocalHosts` (default: the bundled Compose service names `ollama`, `hemou-ollama`, `ocr`, `hemou-ocr`). A globally configured OpenAI/Azure OpenAI/GitHub Copilot client or a remote OCR/Ollama endpoint is never treated as local.
- When no stage provider is bound, the router uses the global client unchanged only if it is verified local (offline default preserved). Otherwise the global client is treated as external: the source egress policy (`D1`) is evaluated against it, allowed calls are wrapped with the same audit (and redaction) as bound providers, and denied calls fail closed with a `Denied` audit. If the ingestion context is incomplete (no snapshot, profile, or source name) and the global client is not verified local, the stage fails closed (`ingestion_context_missing`). Chat/RAG answering outside ingestion is unaffected.
- When external egress is denied (`D3`), extraction and OCR fall back only to a verified-local global client; otherwise the stage fails closed. Bound providers declared `is_external = false` by an administrator are trusted as local. Embedding never falls back across providers with differing `embedding_dimensions`; binding-time validation (`admin.embedding_dimension_mismatch`) and runtime `EmbeddingDimensionMismatchException` prevent vector-space corruption.
- Every routed ingestion call and egress denial/fallback emits `ExternalAiIngestionAuditedV1` through the transactional outbox (provider ID/kind, model, stage, source, document ID, token counts, latency, outcome/denial reason — zero prompts, bodies, keys, or query strings).
- **Audit durability and crash semantics:** audit persistence is asynchronous (`ScopedIntegrationEventOutbox.PersistImmediateAsync`) and failures are never swallowed. For every external call, an `Allowed` decision record is durably inserted into `hemou_meta.outbox_messages` **before** the external HTTP request; if that insert fails, no request is sent and the ingestion step fails closed. After the call, a `Succeeded`/`Failed` outcome record (tokens, latency) is inserted; if that insert fails, the ingestion step fails rather than continuing silently. `Denied`/`FallbackLocal` decisions are persisted before the router returns; a persistence failure fails closed. The pre-egress insert and the external HTTP side effect are not atomic: the only possible gap is a missing outcome record when the process crashes between the external call and the outcome insert, in which case the durable `Allowed` record still evidences the egress.
- **Pre-egress PII redaction (`pii_redaction_before_external`, default `true`):** an always-active built-in `ExternalEgressPiiRedactor` (independent of audit redaction settings) masks emails, phone numbers, SSNs and labeled national/passport IDs, Luhn-valid card numbers, API keys/tokens (`sk-?`, GitHub, Slack, AWS access keys, secret assignments), `Bearer` tokens/JWTs, and IPv4/IPv6 addresses, plus any configured `Hemou:Audit:PiiPatterns`, in **every** external embedding input and **all** text content of external extraction/classification messages; non-text message content fails closed. Raw OCR page images cannot be redacted, so when the source requires pre-redaction, external OCR egress is refused (`pii_redaction_requires_local_ocr`): the router falls back to a verified-local OCR (`FallbackLocal` audit) or fails closed (`Denied` audit). Administrators must disable PII pre-redaction on a source to use an external OCR provider (the Admin UI states this).
- **Resilience pipeline lifecycle:** per-provider pipelines (rate limiter, circuit breaker) are cached by provider ID and a configuration fingerprint (provider kind, endpoint, model/deployment, auth scheme/header, secret reference, `max_requests_per_minute`, external flag, embedding dimensions). Admin snapshot refreshes with unchanged provider configuration reuse the same pipeline, preserving rate-limit windows and breaker state; a changed or removed/inactive provider disposes its old pipeline and rate limiter.
### 4. SSRF and DNS-Rebinding Defense + Safe Connection Probe
- `ExternalEndpointValidator` requires `https://` outside `Development` (HTTP loopback allowed only when `Hemou:ExternalAi:AllowInsecureLoopbackForDevelopment = true`), rejects userinfo/fragments, enforces optional `Hemou:ExternalAi:AllowedHosts`, and blocks loopback, RFC 1918, link-local (`169.254.0.0/16` metadata), CGNAT, `0.0.0.0/8`, `::1`, `fc00::/7`, `fe80::/10`, and IPv4-mapped IPv6 addresses.
- Named `HttpClient "HemouExternalAi"` uses `SocketsHttpHandler.ConnectCallback` to re-validate every resolved IP address at TCP connect time (preventing DNS rebinding), sets `AllowAutoRedirect = false`, caps response buffer size (`MaxResponseBytes`), and configures `UseProxy`. Every external provider adapter ? including `Ollama` providers (`OllamaApiClient` is constructed over the factory client with its `BaseAddress` set) and external HTTP OCR ? sends requests only through this client.
- `POST /api/admin/ai-providers/{id}/test-connection` (`IAiProviderConnectionProbe`) sends a minimal probe through `"HemouExternalAi"`, returns `{ status, latencyMs, model, dimensions?, errorCode? }` with fixed enum-like error codes (`secret_unresolved`, `endpoint_blocked`, `unauthorized`, `rate_limited`, `upstream_error`, `timeout`, `dimension_mismatch`), never echoes keys or raw upstream bodies, and records `AdminChangeAuditedV1` (`AiProviderConnectionTested`).

## Alternatives Considered

- **WireMock.Net in test suite:** Rejected to avoid expanding the transitive NuGet license/dependency surface; in-process `WebApplication` loopback servers and fake `HttpMessageHandler`s provide full coverage with zero new packages.
- **DataProtection-encrypted secrets stored in PostgreSQL:** Deferred to avoid introducing key-ring management and write-only secret rotation complexity in `v1.1.0`; `env:` and `file:` references satisfy single-VM and container secret mounts cleanly.

## Consequences

- Operators can mix local Ollama and external API-key providers per index profile and ingestion stage without risking secret leakage, SSRF, or accidental egress from `Confidential`/`Restricted` sources.
- Changing a profile's embedding provider requires re-indexing when dimensions differ, enforced at both binding time and runtime.

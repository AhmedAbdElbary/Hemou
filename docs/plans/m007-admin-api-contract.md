# M7 Admin API Contract Freeze (`FR-ADM-1`, `US-6`)

> **Status:** Frozen contract for Phase B backend implementation & parallel Angular Admin UI development.
> **Scope:** `/api/admin/...` routes, request/response JSON shapes, validation rules, RBAC, and transactional audit guarantees.

---

## 1. Cross-Cutting Rules

1. **Authorization:** Every `/api/admin/...` endpoint requires the `RequireAdmin` authorization policy.
   - Unauthenticated requests → `401 Unauthorized` (`ProblemDetails`).
   - Authenticated non-`Admin` users → `403 Forbidden` (`ProblemDetails`).
2. **Transactional Audit (`AdminChangeAuditedV1`):**
   - Every mutating endpoint (`POST`, `PUT`, `PATCH`, `DELETE`) MUST emit `AdminChangeAuditedV1` via `IIntegrationEventOutbox` **inside the same database transaction** as the configuration/state mutation (`OutboxUnitOfWorkDecorator`).
   - `AdminChangeAuditedV1` records `actor_principal`, `action_type`, `resource_type`, `resource_id`, `correlation_id`, and a redacted summary of changed fields — **never** secret values or API keys.
3. **Zero Secret Exposure:**
   - Endpoints returning AI provider or connector configurations MUST return `secretRef` (e.g., env var / vault key name) and `hasSecret: bool` only — **never** raw `apiKey`, `clientSecret`, or credentials.
4. **Validation:** Invalid payloads return `400 Bad Request` (`ValidationProblemDetails`).

---

## 2. Endpoints

### 2.1 Sources (`/api/admin/sources`)

- **`GET /api/admin/sources`**
  - **Response (`200 OK`):** `AdminSourceDto[]`
    ```json
    [
      {
        "name": "docs-dev",
        "kind": "Document",
        "rootPath": "./samples/docs",
        "indexProfile": "docs",
        "allowedPrincipals": ["group:engineering"],
        "enabled": true,
        "updatedAtUtc": "2026-12-01T12:00:00Z"
      }
    ]
    ```
- **`PUT /api/admin/sources/{name}`** (Create or update)
  - **Request:**
    ```json
    {
      "kind": "Document",
      "rootPath": "./samples/docs",
      "indexProfile": "docs",
      "allowedPrincipals": ["group:engineering"],
      "enabled": true
    }
    ```
  - **Validation:** `name` non-empty kebab/alphanumeric (`<= 64` chars); `allowedPrincipals` non-empty (deny-by-default); `indexProfile` must reference an existing profile.
  - **Response (`200 OK`):** `AdminSourceDto`

### 2.2 Jobs & Dead-Letter Retry (`/api/admin/jobs`)

- **`GET /api/admin/jobs?status=&source=&limit=50&offset=0`**
  - **Response (`200 OK`):**
    ```json
    {
      "items": [
        {
          "id": "00000000-0000-0000-0000-000000000001",
          "source": "docs-dev",
          "kind": "FullSync",
          "status": "DeadLettered",
          "retryCount": 3,
          "discovered": 10,
          "processed": 9,
          "failed": 1,
          "errorMessage": "Worker timed out.",
          "requestedAtUtc": "2026-12-01T12:00:00Z",
          "completedAtUtc": "2026-12-01T12:05:00Z"
        }
      ],
      "totalCount": 1
    }
    ```
- **`POST /api/admin/jobs/{id:guid}/retry`**
  - **Behavior:** Resets a `Failed` or `DeadLettered` job back to `Queued` (or creates a follow-up queued job preserving lineage) and wakes `IIngestionWakeupSignal`. Returns `409 Conflict` if the job is `Queued`, `Running`, or `Completed`, or if another active job exists for the source.
  - **Response (`200 OK`):** Updated `AdminJobDto`.

### 2.3 File Formats (`/api/admin/formats`)

- **`GET /api/admin/formats`**
  - **Response (`200 OK`):** `AdminFormatDto[]`
    ```json
    [
      {
        "name": "docx",
        "extensions": [".docx"],
        "mimeTypes": ["application/vnd.openxmlformats-officedocument.wordprocessingml.document", "application/zip"],
        "enabled": true,
        "maxBytes": 52428800,
        "parserName": "Docx"
      }
    ]
    ```
- **`PUT /api/admin/formats/{name}`** (Create or update format rule in persisted `FormatRegistry`)
  - **Request:**
    ```json
    {
      "extensions": [".dxf"],
      "mimeTypes": ["application/dxf", "text/plain"],
      "enabled": true,
      "maxBytes": 20971520,
      "parserName": "PlainText"
    }
    ```
  - **Validation:** `extensions` non-empty (each starting with `.`); `mimeTypes` non-empty; `maxBytes` > 0 when set; `parserName` must match a registered `IDocumentParser.Name` when `enabled == true`.
  - **Response (`200 OK`):** `AdminFormatDto`

### 2.4 Document Types & Field Schemas (`/api/admin/document-types`)

- **`GET /api/admin/document-types`**
  - **Response (`200 OK`):** `AdminDocumentTypeDto[]`
    ```json
    [
      {
        "name": "Drawing",
        "description": "Engineering CAD drawing",
        "classifierRules": [
          { "pattern": "TEMPLATE:ISO-A3-STD", "weight": 1.0 }
        ],
        "fields": [
          {
            "name": "drawing_number",
            "dataType": "String",
            "required": true,
            "validationRegex": "^[A-Z0-9-]+$",
            "isPersonalData": false
          }
        ]
      }
    ]
    ```
- **`PUT /api/admin/document-types/{name}`**
  - **Validation:** `name` non-empty (`<= 64` chars); field names unique and MUST NOT match `Document.ForbiddenMetadataKeys` (`allowed_principals`, `allowedprincipals`, `acl`, `principals`); `validationRegex` must compile with bounded timeout.
  - **Response (`200 OK`):** `AdminDocumentTypeDto`

### 2.5 Extraction / Title-Block Templates (`/api/admin/templates`)

- **`GET /api/admin/templates`**
  - **Response (`200 OK`):** `AdminTemplateDto[]`
    ```json
    [
      {
        "id": "iso-a3-standard",
        "documentType": "Drawing",
        "signatureRules": ["TEMPLATE:ISO-A3-STD"],
        "zones": [
          {
            "fieldName": "drawing_number",
            "normalizedLeft": 0.72,
            "normalizedBottom": 0.04,
            "normalizedRight": 0.90,
            "normalizedTop": 0.09
          }
        ]
      }
    ]
    ```
- **`PUT /api/admin/templates/{id}`**
  - **Validation:** `signatureRules` non-empty; each zone coordinate in `[0.0, 1.0]` with `normalizedLeft < normalizedRight` and `normalizedBottom < normalizedTop`.
  - **Response (`200 OK`):** `AdminTemplateDto`

### 2.6 Index Profiles (`/api/admin/index-profiles`)

- **`GET /api/admin/index-profiles`**
  - **Response (`200 OK`):** `AdminIndexProfileDto[]`
    ```json
    [
      {
        "name": "docs",
        "embeddingModel": "qwen3-embedding:0.6b",
        "embeddingDimensions": 1024,
        "fullTextConfig": "english",
        "targetTokens": 400,
        "maxTokens": 600,
        "overlapTokens": 50
      }
    ]
    ```
- **`PUT /api/admin/index-profiles/{name}`**
  - **Validation:** `embeddingDimensions` in `[64, 4096]`; `targetTokens > 0`; `maxTokens >= targetTokens`; `overlapTokens >= 0 && overlapTokens < targetTokens`.
  - **Response (`200 OK`):** `AdminIndexProfileDto`

### 2.7 AI Providers & Models (`/api/admin/ai-providers`)

- **`GET /api/admin/ai-providers`**
  - **Response (`200 OK`):** `AdminAiProviderDto[]`
    ```json
    [
      {
        "id": "default-chat",
        "role": "Chat",
        "provider": "Ollama",
        "endpoint": "http://127.0.0.1:11434",
        "model": "llama3.2:3b",
        "deploymentName": null,
        "secretRef": null,
        "hasSecret": false,
        "isActive": true
      }
    ]
    ```
- **`PUT /api/admin/ai-providers/{id}`**
  - **Request:**
    ```json
    {
      "role": "Chat",
      "provider": "AzureOpenAI",
      "endpoint": "https://my-resource.openai.azure.com",
      "model": "gpt-4o-mini",
      "deploymentName": "gpt-4o-mini",
      "secretRef": "HEMOU_AZURE_OPENAI_KEY",
      "isActive": true
    }
    ```
  - **Validation:** `provider` in `{Ollama, AzureOpenAI, OpenAI, CopilotSdk}`; `endpoint` valid absolute URI when required; `secretRef` is an environment/secret-store key name only (raw API keys rejected if detected); changing active chat provider NEVER alters embedding space.
  - **Response (`200 OK`):** `AdminAiProviderDto` (with `hasSecret: bool`, never secret value).

### 2.8 System Settings (`/api/admin/settings`)

- **`GET /api/admin/settings`**
  - **Response (`200 OK`):**
    ```json
    {
      "ocrEnabled": false,
      "ocrLanguages": ["eng"],
      "maxUploadBytes": 52428800,
      "workerTimeoutSeconds": 60,
      "workerMemoryMb": 512,
      "retrievalCacheEnabled": true,
      "retrievalCacheTtlSeconds": 60
    }
    ```
- **`PUT /api/admin/settings`**
  - **Validation:** Numeric bounds matching `OcrOptionsValidator`, `ParsingOptionsValidator`, and `CachingOptions`.
  - **Response (`200 OK`):** Updated settings object.

### 2.9 Reprocess Trigger (`/api/admin/reprocess` — `US-6`)

- **`POST /api/admin/reprocess`**
  - **Request:**
    ```json
    {
      "source": null,
      "onlyOutdated": true
    }
    ```
  - **Behavior:** Delegates to `ReprocessDocumentsCommand` so newly configured formats, document types, templates, or OCR settings re-process stored blobs without code changes.
  - **Response (`202 Accepted`):**
    ```json
    {
      "queuedJobIds": ["00000000-0000-0000-0000-000000000002"]
    }
    ```

---

## 3. Runtime Reload Semantics (Appendix — Routes & Payloads Unchanged)

- **Live Reload (Versioned In-Memory Snapshot via `IAdminConfigurationSnapshotProvider`):**
  - `sources`, `formats`, `document-types`, `templates`, and `settings` (`OcrEnabled`, `MaxUploadBytes`, `WorkerTimeoutSeconds`, `WorkerMemoryMb`, `RetrievalCacheEnabled`, `RetrievalCacheTtlSeconds`) merge the `appsettings` baseline with Postgres `hemou_meta.admin_*` overrides (DB wins; `enabled: false` removes/disables the entry).
  - The snapshot refreshes immediately after any successful Admin commit and periodically (every 30s by default) for multi-instance safety.
- **Restart-Required Changes:**
  - `ai-providers` and `index-profiles` are persisted and audited immediately, and take effect on service restart (changing an `index-profile` embedding model/dimensions requires re-indexing so the vector space never drifts silently).
- **Retrieval Cache (`AclAwareRetrievalCache`):**
  - The invalidation epoch is per-instance (in-memory) and bumped both before projection/source-ACL writes and after transaction commit (`CacheInvalidatingRetrievalProjectionWriter` + `OutboxUnitOfWorkDecorator` + `UpsertAdminSourceHandler`).
  - `Hemou:Caching:RetrievalCacheEnabled` defaults to `false` so multi-instance deployments do not serve stale cross-instance entries unless explicitly enabled for single-instance setups.


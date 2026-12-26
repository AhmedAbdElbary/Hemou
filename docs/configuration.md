# Configuration Reference

All backend settings are bound to strongly typed options classes validated with `ValidateDataAnnotations()` / `IValidateOptions<T>` and `ValidateOnStart()`. No defaults are hardcoded outside configuration files.

## Backend Configuration Keys (`appsettings.json` / Environment Variables)

Use `__` as the hierarchy separator when setting keys via environment variables (e.g., `ConnectionStrings__Hemou`).

| Key | Options Class | Default (`appsettings.json`) | Validation | Description |
| :--- | :--- | :--- | :--- | :--- |
| `ConnectionStrings:Hemou` | `DatabaseOptions` | *(none — required via env/user-secrets)* | `[Required]` | PostgreSQL connection string |
| `Hemou:Persistence:RunMigrationsOnStartup` | `PersistenceOptions` | `false` (`true` in Dev) | `bool` | Run DbUp embedded SQL migrations on startup |
| `Hemou:Auth:Authority` | `AuthOptions` | `""` (`http://localhost:8180/realms/hemou` in Dev) | Either `Authority` or `ValidIssuers` required (`AuthOptionsValidator`) | OIDC authority URL |
| `Hemou:Auth:PublicAuthority` | `AuthOptions` | `null` | Must use `https://` when set in `Production` mode | Optional browser-facing OIDC authority returned by `GET /api/identity/oidc-config` (falls back to `Authority` when unset) |
| `Hemou:Auth:BrowserClientId` | `AuthOptions` | `"hemou-web"` | `string` | Public OIDC client ID returned by `GET /api/identity/oidc-config` |
| `Hemou:Auth:BrowserScope` | `AuthOptions` | `"openid profile email roles groups assets:read workorders:read changerequests:read workorders:write changerequests:write"` | `string` | Space-delimited OIDC scopes returned by `GET /api/identity/oidc-config` |
| `Hemou:Auth:Audience` | `AuthOptions` | `"hemou-api"` | `[Required]` | Expected JWT audience (`ValidateAudience` is always `true`) |
| `Hemou:Auth:ValidIssuers` | `AuthOptions` | `[]` | `string[]` | Explicit allowed JWT issuers |
| `Hemou:Auth:RequireHttpsMetadata` | `AuthOptions` | `true` (`false` in Dev/Compose) | `bool` | Require HTTPS for OIDC metadata discovery |
| `Hemou:Auth:RoleClaimType` | `AuthOptions` | `ClaimTypes.Role` | `string` | Claim type used for mapped roles |
| `Hemou:Auth:GroupClaimType` | `AuthOptions` | `"groups"` | `string` | Claim type used for group memberships |
| `Hemou:Auth:ClockSkewSeconds` | `AuthOptions` | `30` | `[Range(0, 300)]` | JWT expiration clock skew in seconds |
| `Hemou:Ai:Provider` | `AiProviderOptions` | `"Ollama"` | `[Required]`, `"Ollama"` \| `"AzureOpenAI"` \| `"OpenAI"` \| `"CopilotSdk"` | Active AI provider |
| `Hemou:Ai:ChatProvider` | `AiProviderOptions` | `"Ollama"` | `"Ollama"` \| `"AzureOpenAI"` \| `"OpenAI"` \| `"CopilotSdk"` | Active chat completion provider seam (never alters embedding space) |
| `Hemou:Ai:Endpoint` | `AiProviderOptions` | `"http://127.0.0.1:11434"` | `[Required, Url]` | AI provider base URL |
| `Hemou:Ai:ApiKey` | `AiProviderOptions` | `""` | Secret/env ref only for hosted providers | API key for `AzureOpenAI` / `OpenAI` (via env/secret store) |
| `Hemou:Ai:DeploymentName` | `AiProviderOptions` | `""` | Required when `AzureOpenAI` | Azure OpenAI deployment name |
| `Hemou:Ai:ChatModel` | `AiProviderOptions` | `"llama3.2:3b"` | `[Required]` | Chat completion model |
| `Hemou:Ai:EmbeddingModel` | `AiProviderOptions` | `"qwen3-embedding:0.6b"` | `[Required]` | Embedding model |
| `Hemou:Ai:EmbeddingDimensions` | `AiProviderOptions` | `1024` | `[Range(1, 8192)]` | Expected embedding vector length |
| `Hemou:Ai:Temperature` | `AiProviderOptions` | `0.2` | `[Range(0.0, 2.0)]` | Chat sampling temperature |
| `Hemou:Chat:SystemPrompt` | `ChatSettings` | `"You are Hemou..."` | `[Required]` | System prompt for `/api/chat/stream` |
| `Hemou:Chat:MaxMessageLength` | `ChatSettings` | `8000` | `[Range(1, 100000)]` | Max user chat message length |
| `Hemou:Chat:ContextWindowTokens` | `ChatSettings` | `4096` | `[Range(512, 128000)]` | Total context budget (`num_ctx`) |
| `Hemou:Chat:OutputReserveTokens` | `ChatSettings` | `512` | `[Range(64, 16000)]` | Output token reserve (`MaxOutputTokens`) |
| `Hemou:Chat:MaxHistoryTokens` | `ChatSettings` | `1024` | `[Range(0, 32000)]` | Max tokens allocated to prior conversation turns |
| `Hemou:Chat:AbstentionRerankerThreshold` | `ChatSettings` | `0.0` | `double` | Minimum calibrated reranker logit to answer |
| `Hemou:Chat:AbstentionFallbackMinVectorScore` | `ChatSettings` | `0.35` | `[Range(0.0, 1.0)]` | Minimum cosine similarity when reranker is disabled/timed out |
| `Hemou:Chat:AbstentionFallbackRequireKeywordHit` | `ChatSettings` | `true` | `bool` | Require an FTS hit alongside vector score in fallback mode |
| `Hemou:Chat:MaxToolCallsPerTurn` | `ChatSettings` | `3` | `[Range(0, 10)]` | Maximum read-only tool calls per chat turn |
| `Hemou:Chat:MaxToolResultTokens` | `ChatSettings` | `1024` | `[Range(64, 16000)]` | Token cap per tool output payload before post-tool prompt re-budgeting |
| `Hemou:Cors:AllowedOrigins` | `CorsSettings` | `["http://localhost:4200"]` | `[MinLength(1)]` | Allowed CORS origins |
| `Hemou:BlobStore:Provider` | `BlobStoreOptions` | `"LocalFileSystem"` | `[Required]`, `LocalFileSystem` \| `S3` | Blob storage backend (`LocalFileSystem` fails fast in split-role `Api`/`Worker` mode unless `AllowSharedLocalVolumeInSplitRole=true`) |
| `Hemou:BlobStore:LocalRootPath` | `BlobStoreOptions` | `".data/blobs"` (`"../../.data/blobs"` in Dev) | Required when `LocalFileSystem` | Root directory for local blob store |
| `Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole` | `BlobStoreOptions` | `false` | `bool` | Opt-in permitting `LocalFileSystem` in split-role (`Api`/`Worker`) deployments when API and Worker mount a shared volume |
| `Hemou:BlobStore:S3:{ServiceUrl,BucketName,AccessKey,SecretKey,ForcePathStyle}` | `S3BlobStoreOptions` | *(unset)* | Required when `S3` | S3-compatible (SeaweedFS) credentials & endpoint |
| `Hemou:Audit:RetentionDays` | `AuditOptions` | `365` | `[Range(1, 36500)]` | Audit entry retention window (days) |
| `Hemou:Audit:PayloadRetentionDays` | `AuditOptions` | `90` | `[Range(1, 36500)]` | `audit.audit_payloads` retention before purge |
| `Hemou:Audit:EnablePiiRedaction` | `AuditOptions` | `true` | `bool` | Enable field-aware + regex PII redaction |
| `Hemou:Audit:PiiPatterns` | `AuditOptions` | `[]` | `List<string>` | Regex patterns redacted in audit payloads and exports |
| `Hemou:Outbox:{PollIntervalMs,BatchSize,ClaimLeaseSeconds,MaxRetryAttempts}` | `OutboxOptions` | `500`, `50`, `30`, `5` | `[Range(...)]` | Transactional outbox dispatcher polling, lease, and DLQ threshold |
| `Hemou:Observability:{ServiceName,OtlpEndpoint,EnableConsoleExporter,SampleRatio,CaptureGenAiContent}` | `ObservabilityOptions` | `"hemou-api"`, `null`, `false`, `1.0`, `false` | `[Range(0,1)]` | OpenTelemetry tracing/metrics (`CaptureGenAiContent` off by default) |
| `Hemou:Evaluation:{DatasetPath,FrozenEmbeddingsPath,DatasetVersion,RetrievalTopK,Min*}` | `EvaluationOptions` | `"eval/golden-dataset.json"`, `"1.0.0"`, `10`, `0.85`/`0.90`/`0.85`/`0.95` | `[Range(...)]` | Golden dataset path, frozen fixtures, and quality thresholds |
| `Hemou:BlobStore:GcBatchSize` | `BlobStoreOptions` | `100` | `[Range(1, 10000)]` | Max unreferenced blobs deleted per GC run |
| `Hemou:Formats:DefaultMaxBytes` | `FormatRegistryOptions` | `52428800` (50 MiB) | `[Range(1, long.MaxValue)]` | Default max file size |
| `Hemou:Formats:ParseTimeoutSeconds` | `FormatRegistryOptions` | `30` | `[Range(1, 3600)]` | Per-document parse timeout |
| `Hemou:Formats:MaxPages` | `FormatRegistryOptions` | `500` | `[Range(1, 100000)]` | Max PDF pages per document |
| `Hemou:Formats:SniffHeadBytes` | `FormatRegistryOptions` | `512` | `[Range(16, 65536)]` | Header bytes read by magic-byte sniffer |
| `Hemou:Formats:DeniedExtensions` | `FormatRegistryOptions` | `[".exe",".dll",".bat",".cmd",".ps1",".sh",".msi"]` | `string[]` | Extensions always rejected as `Denied` |
| `Hemou:Formats:DeniedMimeTypes` | `FormatRegistryOptions` | `["application/x-msdownload",...]` | `string[]` | Sniffed MIME types always rejected as `Denied` |
| `Hemou:Formats:Rules` | `FormatRuleOptions[]` | `pdf`, `markdown`, `text` enabled | `Name` `[Required]`, `MaxBytes` `[Range(1, long.MaxValue)]` | Format-to-parser rules |
| `Hemou:Parsing:HeaderFooterMinPages` | `ParsingOptions` | `3` | `[Range(2, 100)]` | Min pages before header/footer band detection runs |
| `Hemou:Parsing:HeaderFooterRepeatThreshold` | `ParsingOptions` | `0.6` | `[Range(0.1, 1.0)]` | Fraction of pages a band line must repeat across |
| `Hemou:Knowledge:TokenCounter:CharsPerToken` | `TokenCounterOptions` | `3.5` | `[Range(1.0, 10.0)]` | Token estimator ratio |
| `Hemou:Knowledge:TokenCounter:SafetyMarginRatio` | `TokenCounterOptions` | `0.05` | `[Range(0.0, 1.0)]` | Safety margin added to token estimates |
| `Hemou:Knowledge:Library:DefaultPageSize` | `LibraryQueryOptions` | `20` | `[Range(1, 200)]` | Default page size for library/jobs queries |
| `Hemou:Knowledge:Library:MaxPageSize` | `LibraryQueryOptions` | `100` | `[Range(1, 500)]` | Maximum allowed page size |
| `Hemou:Knowledge:IndexProfiles:{name}` | `IndexProfileOptions` | `docs` (`qwen3-embedding:0.6b`, `1024`, `english`, `400/512/50`); `code` (`simple`, `300/512/40`); `api_specs` (`nomic-embed-text`, `768`, `simple`, `300/512/0`) | Distinct embedding model/dimensions supported per profile with strict dimension isolation; `0 <= Overlap < Target <= Max`; `api_specs` dimensions must stay `768` to match the 0017 HNSW partial index | Retrieval index profile configuration (`docs`, `code`, `api_specs`). `api_specs` indexes one chunk per API operation/channel/RPC/message (overlap `0`); chunk text is truncated to `MaxTokens` |
| `Hemou:CodeKnowledge:WorkspaceRoot` | `CodeKnowledgeOptions` | `".data/code-knowledge/repos"` | `string` | Root directory for bare Git workspaces |
| `Hemou:CodeKnowledge:SnapshotRoot` | `CodeKnowledgeOptions` | `".data/code-knowledge/snapshots"` | `string` | Offline immutable commit snapshot storage root |
| `Hemou:CodeKnowledge:MaxRepoBytes` | `CodeKnowledgeOptions` | `104857600` (100 MiB) | `long > 0` | Max repository size quota |
| `Hemou:CodeKnowledge:MaxObjectBytes` | `CodeKnowledgeOptions` | `5242880` (5 MiB) | `long > 0` | Max single Git object size quota |
| `Hemou:CodeKnowledge:MaxDownloadBytes` | `CodeKnowledgeOptions` | `104857600` (100 MiB) | `long > 0` | Max bytes downloaded per sync |
| `Hemou:CodeKnowledge:MaxWorkspaceDiskBytes` | `CodeKnowledgeOptions` | `524288000` (500 MiB) | `long > 0` | Max total disk usage across all workspaces |
| `Hemou:CodeKnowledge:MaxFileCount` | `CodeKnowledgeOptions` | `10000` | `int > 0` | Max tracked files per repository |
| `Hemou:CodeKnowledge:MaxFileSizeBytes` | `CodeKnowledgeOptions` | `1048576` (1 MiB) | `long > 0` | Max source file size indexed |
| `Hemou:CodeKnowledge:SyncTimeoutSeconds` | `CodeKnowledgeOptions` | `120` | `int > 0` | Per-sync execution deadline (seconds) |
| `Hemou:CodeKnowledge:DefaultCloneDepth` | `CodeKnowledgeOptions` | `1` | `int > 0` | Default shallow fetch depth |
| `Hemou:CodeKnowledge:AllowedProtocols` | `CodeKnowledgeOptions` | `"https:file"` | `string` | Colon-delimited allowed Git URL protocols |
| `Hemou:CodeKnowledge:ExcludeGlobs` | `CodeKnowledgeOptions` | `["**/node_modules/**","**/bin/**","**/obj/**","**/.git/**"]` | `List<string>` | Globs excluded during repository indexing |
| `Hemou:CodeKnowledge:Repositories` | `CodeKnowledgeRepositoryOptions[]` | `[]` | `{Name, RemoteUrl, Branch, AllowedPrincipals, CredentialSecretName}` | Configured Git repositories for Track B |
| `Hemou:CodeKnowledge:Contracts:MaxSchemaDepth` | `ApiContractParsingOptions` | `32` | `int > 0` | Max `$ref`/import chain and rendered schema depth |
| `Hemou:CodeKnowledge:Contracts:MaxSpecFileBytes` | `ApiContractParsingOptions` | `1048576` (1 MiB) | `int > 0` | Max contract file size |
| `Hemou:CodeKnowledge:Contracts:MaxReferencedFiles` | `ApiContractParsingOptions` | `64` | `int > 0` | Max referenced files per contract |
| `Hemou:CodeKnowledge:Contracts:MaxTotalReferencedBytes` | `ApiContractParsingOptions` | `8388608` (8 MiB) | `long > 0` | Max total bytes of referenced files per contract |
| `Hemou:CodeKnowledge:Contracts:MaxExpandedNodes` | `ApiContractParsingOptions` | `200000` | `int > 0` | Max nodes produced by alias/ref expansion |
| `Hemou:CodeKnowledge:Contracts:ParseTimeoutSeconds` | `ApiContractParsingOptions` | `10` | `int > 0` | Per-contract parse deadline (seconds) |
| `Hemou:CodeKnowledge:Graph:Organization` | `ServiceGraphOptions` | `"local"` | Required | M10 organization slug used in canonical keys (`service:{org}/{app}`, `endpoint:http:{org}/{app}:…`) |
| `Hemou:CodeKnowledge:Graph:ServiceAliases` | `ServiceGraphOptions` | `{}` | Non-empty keys and values | Maps repository, compose, or host names to one service name; nodes merge only on an exact key or a configured alias |
| `Hemou:CodeKnowledge:Graph:MaxSourceFileBytes` | `ServiceGraphOptions` | `1048576` (1 MiB) | `1..16 MiB` | Max source/manifest file size read by graph extractors |
| `Hemou:CodeKnowledge:Graph:MaxFilesPerSlice` | `ServiceGraphOptions` | `5000` | `1..100000` | Max files scanned per repository graph slice rebuild |
| `Hemou:CodeKnowledge:Graph:MaxEdgesPerSlice` | `ServiceGraphOptions` | `20000` | `1..500000` | Max edges stored per repository graph slice |
| `Hemou:CodeKnowledge:Graph:MaxTraversalDepth` | `ServiceGraphOptions` | `4` | `1..8` | Server cap on impact traversal depth; larger requested depths are clamped (`GET /api/graph/limits`) |
| `Hemou:CodeKnowledge:Graph:MaxExpandedNodes` | `ServiceGraphOptions` | `200` | `1..10000` | Max nodes returned per traversal (`truncationReason = nodes`) |
| `Hemou:CodeKnowledge:Graph:MaxExpandedEdges` | `ServiceGraphOptions` | `500` | `1..50000` | Max edges expanded per traversal (`truncationReason = edges`) |
| `Hemou:CodeKnowledge:Graph:QueryTimeoutSeconds` | `ServiceGraphOptions` | `2` | `1..30` | Transaction-local `statement_timeout` for traversal (`truncationReason = timeout`). Also applies to GraphRAG, which goes through the same read service |
| `Hemou:Ingestion:MaxUploadBytes` | `IngestionOptions` | `52428800` (50 MiB) | `[Range(1, 524288000)]` | Maximum single-document upload size (`POST /api/ingestion/uploads`) |
| `Hemou:Ingestion:UploadDefaultPrincipals` | `IngestionOptions` | `[]` | `string[]` | Default ACL principals added alongside uploader `user:{sub}` on upload |
| `Hemou:Ingestion:EnableWorker` | `IngestionOptions` | `true` | `bool` | Enables background `IngestionWorker` |
| `Hemou:Ingestion:WorkerPollIntervalSeconds` | `IngestionOptions` | `5` | `[Range(1, 3600)]` | Worker poll interval |
| `Hemou:Ingestion:MaxConcurrency` | `IngestionOptions` | `1` | `[Range(1, 32)]` | Worker concurrency |
| `Hemou:Ingestion:StaleJobTimeoutSeconds` | `IngestionOptions` | `300` | `[Range(5, 86400)]` | Heartbeat age before `Running` job is reclaimed |
| `Hemou:Ingestion:LeaseRenewalIntervalSeconds` | `IngestionOptions` | `60` | `[Range(1, 3600)]`, must be `< StaleJobTimeoutSeconds` | Background lease heartbeat renewal interval |
| `Hemou:Ingestion:EmbeddingBatchSize` | `IngestionOptions` / `EmbeddingBatchOptions` | `16` | `[Range(1, 512)]` | Texts per embedding API call |
| `Hemou:Ingestion:Sources` | `IngestionSourceOptions[]` | `[]` (`docs-dev` in Dev) | Unique `Name`, `RootPath`, `IndexProfile`, non-empty `AllowedPrincipals` | Configured ingestion sources |
| `Hemou:Health:AiTimeoutSeconds` | `HealthCheckOptions` | `5` | `[Range(1, 60)]` | Timeout for AI probe in `GET /api/health` |
| `Hemou:Health:DatabaseTimeoutSeconds` | `HealthCheckOptions` | `5` | `[Range(1, 60)]` | Timeout for DB probe in `GET /api/health` |
| `Hemou:DocumentIntelligence:ConfidenceThreshold` | `DocumentTypeRegistryOptions` | `0.70` | `(0.0, 1.0]` | Default minimum confidence before routing to `NeedsReview` |
| `Hemou:DocumentIntelligence:TitleBlockTemplates` | `TitleBlockTemplateOptions[]` | `iso-a3-standard`, `ansi-b-compact` | Unique `Id`, normalized `[0,1]` zones (`Left < Right`, `Bottom < Top`) | Title-block signature rules and normalized field zones |
| `Hemou:DocumentIntelligence:Types` | `DocumentTypeOptions[]` | `Drawing`, `TechnicalSpecification`, `Certificate`, `Generic` | Unique `Name`, unique field names, known validator/normalizer keys, valid template refs | Data-driven document types, classifier rules, and field schemas (with `IsPersonalData`) |
| `Hemou:DocumentIntelligence:Classification:ClassifierVersion` | `ClassificationOptions` | `"1.0.0"` | `string` | Version stamped onto `documents.classifier_version` |
| `Hemou:DocumentIntelligence:Classification:RuleConfidence` | `ClassificationOptions` | `0.95` | `[Range(0.01, 1.0)]` | Max confidence assigned by `RuleBasedClassifier` |
| `Hemou:DocumentIntelligence:Classification:FeatureThreshold` | `ClassificationOptions` | `0.65` | `[Range(0.01, 1.0)]` | Minimum score for `FeatureScoringClassifier` to short-circuit LLM |
| `Hemou:DocumentIntelligence:Classification:EnableLlmFallback` | `ClassificationOptions` | `true` | `bool` | Enables strict-JSON LLM classification fallback |
| `Hemou:DocumentIntelligence:Classification:LlmMaxInputChars` | `ClassificationOptions` | `1500` | `[Range(100, 20000)]` | Max first-page characters sent to LLM classifier |
| `Hemou:DocumentIntelligence:Classification:LlmTimeoutSeconds` | `ClassificationOptions` | `10` | `[Range(1, 120)]` | Per-call timeout for LLM classification |
| `Hemou:DocumentIntelligence:Extraction:ExtractorVersion` | `ExtractionOptions` | `"1.0.0"` | `string` | Version stamped onto `documents.extractor_version` and `extracted_fields` |
| `Hemou:DocumentIntelligence:Extraction:EnableLlmFallback` | `ExtractionOptions` | `true` | `bool` | Enables verbatim-grounded LLM region fallback for missing required fields |
| `Hemou:DocumentIntelligence:Extraction:LlmMaxInputChars` | `ExtractionOptions` | `1500` | `[Range(100, 20000)]` | Max region characters sent to LLM extractor |
| `Hemou:DocumentIntelligence:Extraction:LlmTimeoutSeconds` | `ExtractionOptions` | `10` | `[Range(1, 120)]` | Per-call timeout for LLM extraction |
| `Hemou:DocumentIntelligence:Extraction:LabelSynonyms` | `ExtractionOptions` | Built-in drawing/spec/cert synonyms | `Dictionary<string, string[]>` | Label synonyms used by `LabelPositionExtractor` |
| `Hemou:DocumentIntelligence:Revisions:IdentityKeyRules` | `RevisionOptions` | `Drawing->drawing_number`, `TechnicalSpecification->spec_number`, `Certificate->certificate_number` | `Dictionary<string, string>` | Maps document type to the metadata field forming its revision identity key |
| `Hemou:DocumentIntelligence:Revisions:Schemes` | `RevisionOptions` | `[["P01","P02","C01","C02"]]` | `string[][]` | Ordered prefix lifecycle revision schemes |
| `Hemou:Knowledge:IndexProfiles:{name}:Retrieval` | `IndexProfileRetrievalOptions` | `VectorWeight=1.0, FtsWeight=1.0, RrfK=60, CandidateLimit=40, FinalTopK=10, HnswIterativeScanMode=strict_order, HnswMaxScanTuples=20000` | Non-negative weights (not both 0) | Per-profile hybrid search & RRF parameters |
| `Hemou:Retrieval:HnswEfSearch` | `RetrievalOptions` | `64` | `[Range(1, 1000)]` | Transaction-local `hnsw.ef_search` |
| `Hemou:Retrieval:HnswIterativeScanMaxTuples` | `RetrievalOptions` | `20000` | `[Range(1, 1000000)]` | Default `hnsw.max_scan_tuples` budget |
| `Hemou:Retrieval:StructuredQuery:MaxRows` | `StructuredQueryOptions` | `50` | `[Range(1, 500)]` | Max rows returned by `StructuredMetadataQuery` |
| `Hemou:Retrieval:Reranker:{Enabled,ModelPath,Expected*Sha256,MaxCandidates,MaxSequenceLength,IntraOpThreads,MaxConcurrency,TopN,TimeoutSeconds}` | `RerankerOptions` | `Enabled=false`, `MaxCandidates=16`, `MaxSequenceLength=256`, `IntraOpThreads=2`, `MaxConcurrency=1`, `TopN=10`, `TimeoutSeconds=2.0` | Validated on startup; SHA-256 required when `Enabled=true` | Local CPU ONNX cross-encoder reranker (provision via `scripts/download-reranker-model.ps1`) |
| `Hemou:Retrieval:Router:EnableLlmClassification` | `QueryRouterOptions` | `false` | `bool` | M9 multi-index router: when `true`, an LLM classifies only queries that no deterministic rule matched. Failures and timeouts fall back to all permitted profiles. |
| `Hemou:Retrieval:Router:LlmTimeoutSeconds` | `QueryRouterOptions` | `2` | `1..60` | Upper bound on the time allowed for LLM classification |
| `Hemou:Retrieval:Router:MaxConcurrentBranches` | `QueryRouterOptions` | `3` | `1..8` | Maximum number of per-profile search branches that run in parallel |
| `Hemou:Retrieval:Router:PerProfileCandidateLimit` | `QueryRouterOptions` | `40` | `1..500` | Candidate cap per profile branch (applied as `min(profile CandidateLimit, this)`) when more than one profile is searched |
| `Hemou:Retrieval:Router:DefaultProfiles` | `QueryRouterOptions` | `["docs","code","api_specs"]` | Non-empty; each value must be `docs`, `code` or `api_specs` | Profiles the router may target in Auto mode, also used for fallback. They are intersected with the configured `IndexProfiles`. Chat `scopes` overrides (`auto`/`docs`/`code`/`api_specs`) bypass routing. |
| `Hemou:Retrieval:GraphRag:Enabled` | `GraphRagOptions` | `true` | `bool` | M10: expand `ImpactIntent` questions through the service graph and fuse graph evidence into retrieval |
| `Hemou:Retrieval:GraphRag:DefaultMaxDepth` | `GraphRagOptions` | `2` | `1..10` | Traversal depth requested by GraphRAG (still clamped to `Hemou:CodeKnowledge:Graph:MaxTraversalDepth`) |
| `Hemou:Retrieval:GraphRag:MaxSeeds` | `GraphRagOptions` | `3` | `1..10` | Max seed terms extracted from the question; expansion runs only when exactly one authorized node matches |
| `Hemou:Retrieval:GraphRag:MaxExpandedChunks` | `GraphRagOptions` | `8` | `1..50` | Max graph evidence hits fused (rank-only RRF) into the retrieval candidates |
| `Hemou:Tools:InternalApiBaseUrl` | `ToolsOptions` | `"http://localhost:5050"` | `[Required, Url]` | Base URL for `Hemou.MockInternalApi` |
| `Hemou:Tools:TimeoutSeconds` | `ToolsOptions` | `10` | `[Range(1, 120)]` | Per-tool execution and token-exchange timeout |
| `Hemou:Tools:RateLimitPerMinute` | `ToolsOptions` | `30` | `[Range(1, 1000)]` | Per-user (`sub`) sliding-window tool invocation limit |
| `Hemou:Tools:EnabledTools` | `ToolsOptions` | `[]` (all read tools) | `string[]` | Optional allow-list of enabled read tool names |
| `Hemou:Tools:TokenForwardingMode` | `ToolsOptions` | `"PassThrough"` | `"PassThrough"` \| `"Rfc8693"` | User-token forwarding strategy to internal APIs |
| `Hemou:Tools:TargetAudience` | `ToolsOptions` | `"hemou-api"` | `[Required]` | Target audience for token exchange |
| `Hemou:Tools:TokenExchange{Endpoint,ClientId,ClientSecret}` | `ToolsOptions` | `""` | Required when `Rfc8693` | OAuth 2.0 RFC 8693 token-exchange endpoint and client credentials |
| `MockInternalApi:Auth:{Authority,ValidAudiences,ValidIssuers,RequireHttpsMetadata,ClockSkewSeconds}` | `MockInternalApiAuthOptions` | `ValidAudiences: ["hemou-api", "hemou-internal-api"]` (`[]` default in C# with `[MinLength(1)]`) | Validated on start | Independent JWT validation in `Hemou.MockInternalApi` |
| `MockInternalApi:Storage:DatabasePath` | `MockInternalApiStorageOptions` | `Path.Combine(Path.GetTempPath(), "hemou-mock-internal-api.db")` | `string` | SQLite file path for durable Mock Internal API records and idempotency log |
| `Hemou:Workflows:ApprovalExpiryMinutes` | `WorkflowsOptions` | `60` | `[Range(1, 10080)]` | Approval request expiration window in minutes |
| `Hemou:Workflows:EnforceSeparationOfDuties` | `WorkflowsOptions` | `true` | `bool` | Prevents requesters from approving or rejecting their own requests |
| `Hemou:Workflows:MaxStepsPerRun` | `WorkflowsOptions` | `10` | `[Range(1, 100)]` | Maximum steps permitted per `WorkflowRun` |
| `Hemou:Workflows:MinRemainingTokenLifetimeSeconds` | `WorkflowsOptions` | `60` | `[Range(0, 3600)]` | Minimum remaining JWT lifetime required to dispatch an approval |
| `Hemou:Workflows:ExpirySweepIntervalSeconds` | `WorkflowsOptions` | `60` | `[Range(5, 3600)]` | Background interval for expiring `Pending` and `ReconfirmationRequired` approvals |
| `Hemou:Workflows:{StaleDispatchTimeoutSeconds,MaxConcurrentDispatchLeases,DispatchLeaseAcquireTimeoutSeconds,DispatchLeaseHeartbeatIntervalSeconds}` | `WorkflowsOptions` | `120`, `16`, `2`, `5` | `[Range(...)]` | Stale dispatch recovery cutoff, host advisory-lock concurrency cap, bounded slot wait timeout (`503` on exhaustion), and lease heartbeat interval |
| `Hemou:Backplane:{Enabled,ReconnectInitialDelaySeconds,ReconnectMaxDelaySeconds,KeepaliveIntervalSeconds}` | `PostgresBackplaneOptions` | `true`, `1`, `30`, `15` | `[Range(...)]` | PostgreSQL `LISTEN`/`NOTIFY` backplane for cross-process retrieval cache invalidation (`hemou_cache_epoch`, fail-closed when disconnected) and Worker-to-API approval SSE relay (`hemou_approval_events`) |
| `Hemou:Parsing:{MaxTableRows,MaxSpreadsheetCells,MaxEmailAttachments,MaxExpandedOfficeBytes,WorkerCpuLimit,WorkerMemoryMb,WorkerTimeoutSeconds,TempStorageQuotaMb}` | `ParsingOptions` | `10000`, `100000`, `25`, `52428800`, `1.0`, `512`, `60`, `256` | Positive bounds (`ParsingOptionsValidator`) | Isolated `Hemou.ParseWorker` resource quotas and Office XML expansion budgets |
| `Hemou:Archives:{MaxDepth,MaxEntryCount,MaxUncompressedBytes,MaxCompressionRatio}` | `ArchivesOptions` | `3`, `500`, `52428800`, `20` | Positive bounds | Safe ZIP extraction limits (bomb & path-traversal protection) |
| `Hemou:Ocr:{Enabled,Provider,Endpoint,Concurrency,PerPageTimeoutSeconds,PerDocumentTimeoutSeconds,MaxPixels,MaxPages,Languages}` | `OcrOptions` | `false`, `"Tesseract"`, `http://ocr:8884`, `1`, `15`, `120`, `25000000`, `100`, `["eng"]` | `OcrOptionsValidator` (`Concurrency=1` default) | Optional isolated OCR worker settings (disabled by default) |
| `Hemou:Security:{EnableHsts,CspPolicy}` | `SecurityHeadersOptions` | `false` (`true` in Prod), strict CSP | Non-empty `CspPolicy` | HTTP security headers middleware |
| `Hemou:Security:RateLimit:{ChatRequestsPerMinute,UploadRequestsPerMinute,ApiRequestsPerMinute}` | `RateLimitOptions` | `20`, `10`, `120` | `[Range(1, 10000)]` | Per-user / per-IP ASP.NET Core rate-limiting buckets (`429` + `Retry-After`) |
| `Hemou:Guardrails:{Enabled,BlockDirectInjection,MaxIndirectRiskScore}` | `GuardrailsOptions` | `true`, `true`, `0.7` | `[Range(0.0, 1.0)]` | `IPromptGuardrail` direct & indirect prompt-injection protection |
| `Hemou:Resilience:{RetryCount,BaseDelayMs,CircuitBreakerFailureRatio,BreakDurationSeconds,RequestTimeoutSeconds}` | `ResilienceOptions` | `2`, `200`, `0.5`, `30`, `30` | Positive bounds / `(0,1]` ratio | Polly v8 retry, circuit breaker, and timeout policies |
| `Hemou:Caching:{EmbeddingCacheMaxEntries,RetrievalCacheEnabled,RetrievalCacheTtlSeconds}` | `CachingOptions` | `10000`, `false`, `60` | Non-negative bounds; `RetrievalCacheEnabled=true` rejected in split-role (`Api`/`Worker`) mode | Bounded embedding cache & ACL-aware retrieval cache (fail-fast rejected when `Hemou:Runtime:Role` is `Api` or `Worker` until cross-process cache invalidation Work Item A2 is implemented) |
| `Hemou:Ingestion:MaxJobRetries` | `IngestionOptions` | `3` | `[Range(1, 20)]` | Max retries before `IngestionJob` transitions to `DeadLettered` |
| `Hemou:Deployment:Mode` | `DeploymentOptions` | `"Local"` | `Local` \| `Production` | Deployment topology; `Production` enables strict `ProductionConfigStartupValidator` checks (HTTPS authority, HSTS, https-only CORS, DB TLS) |
| `Hemou:Runtime:Role` | `RuntimeOptions` | `"All"` | `All` \| `Api` \| `Worker` (`RuntimeOptionsValidator`) | Process role split (O1 A1): `All` runs API + background workers; `Api` runs HTTP/SSE only; `Worker` runs background workers only. Split-role mode requires `S3` blob storage (or `AllowSharedLocalVolumeInSplitRole=true`) and rejects `RetrievalCacheEnabled=true` |
| `Hemou:Deployment:AllowInsecureOidcMetadataInLocalMode` | *(raw config, validator only)* | `false` | Honoured only with `Mode=Local` | Explicit opt-in set by `docker-compose.local.yml` so the in-network HTTP Keycloak passes the validator with `RequireHttpsMetadata=false`; logs a startup warning. Never set in production |
| `Hemou:Tls:CertificateSource` | `TlsOptions` | `"Acme"` | `Acme` \| `Mounted` | Caddy TLS certificate source (ADR 0015) |
| `Hemou:Ai:HostingMode` | `AiProviderOptions` | `"Ollama"` | `Ollama` \| `Vllm` \| `Hosted` | Where model inference is hosted |
| `Hemou:Database:{RequireTls,ExpectedPgMajorVersion,RequirePgVector}` | `DatabaseSafetyOptions` | `false`, `17`, `true` | Checked by `DatabasePreflightChecker` before DbUp | DB TLS (`SSL Mode=Require/VerifyCA/VerifyFull`), PostgreSQL major version, `pgvector` availability; superuser role rejected in `Production` mode |
| `Hemou:Database:{PreMigrationBackupRequired,PreMigrationBackupMarkerPath,PreMigrationBackupMaxAgeMinutes}` | `DatabaseSafetyOptions` | `false`, `.data/backups/pre-migration.marker.json`, `60` | `PreMigrationBackupGate` | Blocks pending migrations unless `scripts/ops/pre-migration-backup.*` wrote a fresh JSON marker (`completedAtUtc`, `sha256`, `target`) |
| `Hemou:Observability:{MetricsExportEnabled,AlertmanagerUrl}` | `ObservabilityOptions` | `true`, `""` | — | OTel metrics export (incl. `OpsMetrics` queue gauges) and Alertmanager endpoint |
| `Hemou:Compliance:{AccessReviewExportEnabled,RetentionPolicyVersion}` | `ComplianceOptions` | `true`, `"1.0"` | `ValidateOnStart` | `GET /api/admin/access-review` (Admin-only, audited as `AccessReviewExported`) |
| `Hemou:Privacy:{DsrExportMaxAgeHours,DsrRecordRetentionDays,AuditTombstoneReasonCode}` | `PrivacyOptions` | `24`, `365`, `"gdpr-erasure"` | `ValidateOnStart` | GDPR DSR export download window, DSR record retention, and audit tombstone reason code (`/api/privacy/data-subject-requests`) |
| `Hemou:Slo:*`, `Hemou:Backup:*`, `Hemou:LoadTest:*` | *(ops/docs; not bound by the API)* | see `appsettings.json` | — | SLO targets, backup schedule/retention/`MaxAgeAlertHours` (26 h alert), and JMeter targets consumed by `scripts/ops`, `docker/observability` rules, and `tests/Hemou.LoadTests` |

Outside the `Development` environment, `ProductionConfigStartupValidator` runs before migrations and fails fast on `RequireHttpsMetadata=false` (unless `Mode=Local` **and** `AllowInsecureOidcMetadataInLocalMode=true`), anonymous dashboard flags, wildcard CORS, missing DB TLS (when required), and weak/default passwords or secrets.

### SeaweedFS S3-Compatible `Hemou:BlobStore` Example

```json
"Hemou": {
  "BlobStore": {
    "Provider": "S3",
    "S3": {
      "ServiceUrl": "http://seaweedfs:8333",
      "BucketName": "hemou-blobs",
      "AccessKey": "hemou",
      "SecretKey": "change_me",
      "ForcePathStyle": true
    }
  }
}
```

## Docker Compose Environment Variables (`.env`)

Every variable in `docker-compose.yml` uses `:?` fail-fast interpolation.

| Variable | Example (`.env.example`) | Description |
| :--- | :--- | :--- |
| `HEMOU_PG_DB` | `hemou` | Postgres database name |
| `HEMOU_PG_USER` | `hemou` | Postgres user |
| `HEMOU_PG_PASSWORD` | `change_me` | Postgres password (replace locally; never commit `.env`) |
| `HEMOU_PG_PORT` | `5432` | Host port mapped to Postgres |
| `HEMOU_OLLAMA_PORT` | `11434` | Host port mapped to Ollama |
| `HEMOU_OLLAMA_IMAGE_TAG` | `0.40.18` | Pinned Ollama image tag |
| `HEMOU_API_PORT` | `5000` | Host port mapped to `Hemou.Api` |
| `HEMOU_WEB_PORT` | `4200` | Host port mapped to Angular/Nginx UI |
| `HEMOU_AI_CHAT_MODEL` | `llama3.2:3b` | Chat model passed to `Hemou.Api` |
| `HEMOU_AI_EMBEDDING_MODEL` | `qwen3-embedding:0.6b` | Embedding model passed to `Hemou.Api` |
| `HEMOU_AI_EMBEDDING_DIMENSIONS` | `1024` | Embedding dimensions passed to `Hemou.Api` |
| `HEMOU_CORS_ORIGIN` | `http://localhost:4200` | Allowed CORS origin for `Hemou.Api` |
| `HEMOU_S3_PORT` | `8333` | Host port for optional `seaweedfs` (`--profile s3`) |
| `HEMOU_OCR_PORT` | `8884` | Host port for optional isolated `ocr` worker (`--profile ocr`) |
| `OLLAMA_MAX_LOADED_MODELS` | `2` | Max models kept loaded in Ollama RAM |
| `OLLAMA_NUM_PARALLEL` | `1` | Parallel requests per Ollama model |
| `OLLAMA_KEEP_ALIVE` | `5m` | Idle model unload timeout |
| `OLLAMA_FLASH_ATTENTION` | `1` | Enables flash attention |
| `OLLAMA_KV_CACHE_TYPE` | `q8_0` | KV-cache quantization to fit ~4.8 GB RAM |

### M12 External AI Ingestion & Secret Resolution Keys

| Key | Options Class | Default (`appsettings.json`) | Validation | Description |
| :--- | :--- | :--- | :--- | :--- |
| `Hemou:Secrets:Directory` | `SecretOptions` | `""` | Absolute directory path | Root directory for `file:NAME` secret references (path traversal `..` rejected) |
| `Hemou:ExternalAi:AllowInsecureLoopbackForDevelopment` | `ExternalAiOptions` | `false` | `bool` | Allows `http://` loopback endpoints in `Development` only (used for local/test probes) |
| `Hemou:ExternalAi:AllowedHosts` | `ExternalAiOptions` | `[]` | `string[]` | Optional host allowlist for external AI endpoints |
| `Hemou:ExternalAi:TimeoutSeconds` | `ExternalAiOptions` | `60` | `1..600` | HTTP request timeout for `"HemouExternalAi"` client |
| `Hemou:ExternalAi:MaxResponseBytes` | `ExternalAiOptions` | `16777216` (16 MiB) | `long > 0` | Max buffered response size for external AI responses |
| `Hemou:ExternalAi:UseProxy` | `ExternalAiOptions` | `true` | `bool` | Whether `"HemouExternalAi"` honors system HTTP proxy settings |
| `Hemou:ExternalAi:TrustedLocalHosts` | `ExternalAiOptions` | `["ollama", "hemou-ollama", "ocr", "hemou-ocr"]` | `string[]` | Host names (in addition to `localhost` and loopback IPs) whose global Ollama/Tesseract endpoints count as verified local for unbound ingestion stages and denied-egress fallback |

Provider rows in `hemou_meta.admin_ai_providers` (migration `0021`) store reference-only `secret_ref` values such as `env:HEMOU_OPENAI_API_KEY` or `file:openai_key.txt`, capability flags (`supports_embeddings`, `supports_extraction`, `supports_ocr`), `auth_scheme` (`none` \| `bearer` \| `api-key` \| `custom-header`), `auth_header_name`, `is_external`, `embedding_dimensions`, `max_requests_per_minute`, and `max_tokens_per_day`.

> **Upgrade note (migration `0021`):** Any legacy `hemou_meta.admin_ai_providers.secret_ref` value that does not already conform to `^(env|file):[A-Za-z0-9_.\-/]{1,120}$` (without `..`) is set to `NULL` during migration. Re-bind any cleared provider rows to a valid `env:` or `file:` reference, and rotate the upstream API keys if raw keys were ever stored in `secret_ref`.

window.HEMOU_COURSE = window.HEMOU_COURSE || {};

window.HEMOU_COURSE.meta = {
  "verifiedHeadSha": "8e42d08",
  "versionRange": "v0.1.0–v1.1.2 (M0–M12 + O1 A1)",
  "totalModules": 15,
  "totalQuizzes": 58,
  "generatedFromBranch": "ahmedabdelbary-interactive-html-course"
};

window.HEMOU_COURSE.diagrams = {
  "svg-01-layers": {
    "title": "Hemou Clean Architecture 5 Layers and 10 Contexts",
    "caption": "Five-layer modular monolith with Shared Kernel, 8 bounded contexts, and M12 External AI Ingestion Governance.",
    "svg": "<svg viewBox=\"0 0 920 520\" role=\"img\" aria-labelledby=\"t01 d01\">\n  <title id=\"t01\">Hemou Clean Architecture 5 Layers and 10 Contexts</title>\n  <desc id=\"d01\">Five-layer modular monolith with Shared Kernel, 8 bounded contexts, and M12 External AI Ingestion Governance.</desc>\n  <defs>\n    <marker id=\"arr01\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto-start-reverse\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-accent)\"/>\n    </marker>\n  </defs>\n  <rect x=\"8\" y=\"8\" width=\"904\" height=\"504\" rx=\"12\" fill=\"var(--svg-bg)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"24\" y=\"34\" font-size=\"15\" font-weight=\"700\" fill=\"var(--svg-text)\">Hemou 5-Layer Modular Monolith &amp; Bounded Contexts (NetArchTest Enforced)</text>\n\n  <rect x=\"24\" y=\"50\" width=\"872\" height=\"58\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"40\" y=\"74\" font-size=\"13\" font-weight=\"700\" fill=\"var(--svg-accent)\">Hemou.Api (Composition Root &amp; Minimal APIs)</text>\n  <text x=\"40\" y=\"94\" font-size=\"11\" fill=\"var(--svg-muted)\">Minimal APIs · SSE Chat &amp; Approvals · ProblemDetails · OIDC/RBAC · ValidateOnStart · Mediator.SourceGenerator</text>\n\n  <rect x=\"24\" y=\"122\" width=\"872\" height=\"72\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"144\" font-size=\"13\" font-weight=\"700\" fill=\"var(--svg-text)\">Hemou.Infrastructure (Adapters, Persistence &amp; External Boundaries)</text>\n  <text x=\"40\" y=\"164\" font-size=\"11\" fill=\"var(--svg-muted)\">EF Core Write Repos (18 tables) · Dapper Read Stores · DbUp 0001–0025 · IDbSession · Ollama/ONNX/S3/Git/Roslyn · HemouExternalAi</text>\n  <text x=\"40\" y=\"182\" font-size=\"11\" fill=\"var(--svg-muted)\">Hemou.ParseWorker (isolated subprocess) · OutboxDispatcherService · AuditOutboxConsumer · PostgresServiceGraphReadService</text>\n\n  <rect x=\"24\" y=\"208\" width=\"872\" height=\"74\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"230\" font-size=\"13\" font-weight=\"700\" fill=\"var(--svg-text)\">Hemou.Application (Use Cases, Mediator Handlers, Pipeline Behaviors &amp; Public Contracts)</text>\n  <text x=\"40\" y=\"250\" font-size=\"11\" fill=\"var(--svg-muted)\">Commands/Queries · ValidationBehavior · UnitOfWorkBehavior · Public Contracts (IRetrievalProjectionWriter, IServiceGraphReadService, ICurrentUserAccessor)</text>\n  <text x=\"40\" y=\"268\" font-size=\"11\" fill=\"var(--svg-muted)\">Allowed deps: Hemou.Domain, Hemou.SharedKernel, Mediator.Abstractions, Microsoft.Extensions.AI.Abstractions (A-02)</text>\n\n  <rect x=\"24\" y=\"296\" width=\"872\" height=\"142\" rx=\"8\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"40\" y=\"318\" font-size=\"13\" font-weight=\"700\" fill=\"var(--svg-accent)\">Hemou.Domain (Zero Framework/Vendor SDKs — SharedKernel Only)</text>\n\n  <rect x=\"40\" y=\"330\" width=\"196\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"50\" y=\"349\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">1. Knowledge</text>\n  <text x=\"50\" y=\"365\" font-size=\"10\" fill=\"var(--svg-muted)\">Document, StoredBlob, ReviewItem</text>\n\n  <rect x=\"248\" y=\"330\" width=\"196\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"258\" y=\"349\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">2. Retrieval</text>\n  <text x=\"258\" y=\"365\" font-size=\"10\" fill=\"var(--svg-muted)\">IndexProfile, ChunkProjection, Router</text>\n\n  <rect x=\"456\" y=\"330\" width=\"204\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"466\" y=\"349\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">3. Conversation</text>\n  <text x=\"466\" y=\"365\" font-size=\"10\" fill=\"var(--svg-muted)\">Conversation, Message, Citation</text>\n\n  <rect x=\"672\" y=\"330\" width=\"208\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"682\" y=\"349\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">4. Workflow</text>\n  <text x=\"682\" y=\"365\" font-size=\"10\" fill=\"var(--svg-muted)\">WorkflowRun, ApprovalRequest</text>\n\n  <rect x=\"40\" y=\"384\" width=\"158\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"50\" y=\"403\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">5. Identity &amp; Access</text>\n  <text x=\"50\" y=\"419\" font-size=\"10\" fill=\"var(--svg-muted)\">Principal, DSR (0020)</text>\n\n  <rect x=\"208\" y=\"384\" width=\"150\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"218\" y=\"403\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">6. Audit</text>\n  <text x=\"218\" y=\"419\" font-size=\"10\" fill=\"var(--svg-muted)\">Hash-chained AuditEntry</text>\n\n  <rect x=\"368\" y=\"384\" width=\"150\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"378\" y=\"403\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">7. Evaluation</text>\n  <text x=\"378\" y=\"419\" font-size=\"10\" fill=\"var(--svg-muted)\">EvalRun, EvalResult</text>\n\n  <rect x=\"528\" y=\"384\" width=\"184\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"538\" y=\"403\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">8. SoftwareKnowledge</text>\n  <text x=\"538\" y=\"419\" font-size=\"10\" fill=\"var(--svg-muted)\">Repo, CodeUnit, API, GraphSlice</text>\n\n  <rect x=\"722\" y=\"384\" width=\"158\" height=\"44\" rx=\"6\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"732\" y=\"403\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-accent)\">§5.9 M12 Governance</text>\n  <text x=\"732\" y=\"419\" font-size=\"10\" fill=\"var(--svg-text)\">DataClassification, Egress</text>\n\n  <rect x=\"24\" y=\"452\" width=\"872\" height=\"46\" rx=\"8\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"40\" y=\"473\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">Hemou.SharedKernel (.NET BCL Only)</text>\n  <text x=\"40\" y=\"489\" font-size=\"11\" fill=\"var(--svg-text)\">AggregateRoot · Entity · IDomainEvent · Result · DomainError · Principal · AccessControlList · PayloadHasher · DataSubjectPrincipals</text>\n\n  <line x1=\"876\" y1=\"108\" x2=\"876\" y2=\"122\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr01)\"/>\n  <line x1=\"876\" y1=\"194\" x2=\"876\" y2=\"208\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr01)\"/>\n  <line x1=\"876\" y1=\"282\" x2=\"876\" y2=\"296\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr01)\"/>\n  <line x1=\"876\" y1=\"438\" x2=\"876\" y2=\"452\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr01)\"/>\n</svg>"
  },
  "svg-02-x1-sequence": {
    "title": "Decision X1 Per-Document Ingestion Sequence",
    "caption": "Same-UoW atomic commit across Knowledge EF Core aggregates and Retrieval Dapper projections via IDbSession.",
    "svg": "<svg viewBox=\"0 0 920 450\" role=\"img\" aria-labelledby=\"t02 d02\">\n  <title id=\"t02\">Decision X1 Per-Document Ingestion Sequence</title>\n  <desc id=\"d02\">Same-UoW atomic commit across Knowledge EF Core aggregates and Retrieval Dapper projections via IDbSession.</desc>\n  <defs>\n    <marker id=\"arr02\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-accent)\"/>\n    </marker>\n    <marker id=\"arr02ok\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-ok)\"/>\n    </marker>\n  </defs>\n  <rect x=\"8\" y=\"8\" width=\"904\" height=\"434\" rx=\"12\" fill=\"var(--svg-bg)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"24\" y=\"34\" font-size=\"15\" font-weight=\"700\" fill=\"var(--svg-text)\">Decision X1: Atomic Per-Document Ingestion (Single Postgres Transaction via IDbSession)</text>\n\n  <g font-size=\"11\" font-weight=\"700\" text-anchor=\"middle\" fill=\"var(--svg-text)\">\n    <rect x=\"24\" y=\"50\" width=\"128\" height=\"32\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/><text x=\"88\" y=\"70\">IngestionWorker</text>\n    <rect x=\"172\" y=\"50\" width=\"136\" height=\"32\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/><text x=\"240\" y=\"70\">EfCoreUnitOfWork</text>\n    <rect x=\"328\" y=\"50\" width=\"156\" height=\"32\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/><text x=\"406\" y=\"70\">IngestDocumentService</text>\n    <rect x=\"504\" y=\"50\" width=\"176\" height=\"32\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/><text x=\"592\" y=\"70\">Blob / Parse / Chunk / Embed</text>\n    <rect x=\"700\" y=\"50\" width=\"196\" height=\"32\" rx=\"6\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/><text x=\"798\" y=\"70\" fill=\"var(--svg-accent)\">knowledge.* + retrieval.*</text>\n  </g>\n\n  <g stroke=\"var(--svg-border)\" stroke-dasharray=\"4 4\">\n    <line x1=\"88\" y1=\"82\" x2=\"88\" y2=\"420\"/><line x1=\"240\" y1=\"82\" x2=\"240\" y2=\"420\"/>\n    <line x1=\"406\" y1=\"82\" x2=\"406\" y2=\"420\"/><line x1=\"592\" y1=\"82\" x2=\"592\" y2=\"420\"/><line x1=\"798\" y1=\"82\" x2=\"798\" y2=\"420\"/>\n  </g>\n\n  <g font-size=\"11\" fill=\"var(--svg-text)\">\n    <line x1=\"88\" y1=\"108\" x2=\"236\" y2=\"108\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr02)\"/>\n    <text x=\"96\" y=\"102\">1. BeginAsync() + VerifyLeaseInTransactionAsync (lease_token)</text>\n\n    <line x1=\"88\" y1=\"140\" x2=\"402\" y2=\"140\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr02)\"/>\n    <text x=\"96\" y=\"134\">2. IngestFileAsync(file, source)</text>\n\n    <line x1=\"406\" y1=\"172\" x2=\"588\" y2=\"172\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr02)\"/>\n    <text x=\"414\" y=\"166\">3. IBlobStore.PutAsync (SHA-256) + Magic-Byte Sniff</text>\n\n    <line x1=\"406\" y1=\"204\" x2=\"588\" y2=\"204\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr02)\"/>\n    <text x=\"414\" y=\"198\">4. Parse (L1) + Chunk + EmbedAsync (0 calls if unchanged)</text>\n\n    <rect x=\"386\" y=\"220\" width=\"496\" height=\"92\" rx=\"8\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/>\n    <text x=\"398\" y=\"238\" font-weight=\"700\" fill=\"var(--svg-accent)\">Same NpgsqlConnection + NpgsqlTransaction (IDbSession)</text>\n\n    <line x1=\"406\" y1=\"262\" x2=\"794\" y2=\"262\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr02)\"/>\n    <text x=\"414\" y=\"256\">5. EF Core: upsert Document + StoredBlob (knowledge.*)</text>\n\n    <line x1=\"406\" y1=\"296\" x2=\"794\" y2=\"296\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr02)\"/>\n    <text x=\"414\" y=\"290\">6. Dapper: IRetrievalProjectionWriter.ReplaceDocumentChunksAsync (retrieval.*)</text>\n\n    <line x1=\"88\" y1=\"342\" x2=\"236\" y2=\"342\" stroke=\"var(--svg-ok)\" stroke-width=\"2\" marker-end=\"url(#arr02ok)\"/>\n    <text x=\"96\" y=\"336\" fill=\"var(--svg-ok)\" font-weight=\"700\">7. SaveChangesAsync() + CommitAsync() — Atomic Both Schemas</text>\n\n    <rect x=\"88\" y=\"358\" width=\"794\" height=\"46\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"102\" y=\"378\" font-weight=\"700\">Post-Commit vs. Rollback:</text>\n    <text x=\"102\" y=\"395\" fill=\"var(--svg-muted)\">If Commit succeeds -> Dispatch DocumentIndexingCompleted (ChunkCount &gt; 0). If Rollback -> neither knowledge.* nor retrieval.* is modified.</text>\n  </g>\n</svg>"
  },
  "svg-03-doc-intel-locks": {
    "title": "M2 Document Intelligence Pipeline and Sorted Advisory Locks",
    "caption": "Cheapest-first classification, layered extraction with verbatim grounding, and sorted pg_advisory_xact_lock revision sync.",
    "svg": "<svg viewBox=\"0 0 920 460\" role=\"img\" aria-labelledby=\"t03 d03\">\n  <title id=\"t03\">M2 Document Intelligence Pipeline and Sorted Advisory Locks</title>\n  <desc id=\"d03\">Cheapest-first classification, layered extraction with verbatim grounding, and sorted pg_advisory_xact_lock revision sync.</desc>\n  <defs>\n    <marker id=\"arr03\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-accent)\"/>\n    </marker>\n  </defs>\n  <rect x=\"8\" y=\"8\" width=\"904\" height=\"444\" rx=\"12\" fill=\"var(--svg-bg)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"24\" y=\"34\" font-size=\"15\" font-weight=\"700\" fill=\"var(--svg-text)\">M2 Document Intelligence: Cheapest-First Pipeline &amp; Deadlock-Free Revision Locks</text>\n\n  <text x=\"24\" y=\"62\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">A. In-Memory Classification &amp; Layered Extraction (Before Acquiring DB Locks)</text>\n  <g font-size=\"11\" fill=\"var(--svg-text)\">\n    <rect x=\"24\" y=\"76\" width=\"126\" height=\"58\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"34\" y=\"98\" font-weight=\"700\">1. RuleBased</text><text x=\"34\" y=\"116\" fill=\"var(--svg-muted)\">Filename/Regex</text>\n\n    <rect x=\"172\" y=\"76\" width=\"136\" height=\"58\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"182\" y=\"98\" font-weight=\"700\">2. FeatureScoring</text><text x=\"182\" y=\"116\" fill=\"var(--svg-muted)\">Weighted keywords</text>\n\n    <rect x=\"330\" y=\"76\" width=\"138\" height=\"58\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"340\" y=\"98\" font-weight=\"700\">3. LlmFallback</text><text x=\"340\" y=\"116\" fill=\"var(--svg-muted)\">Temp 0 + Char Cap</text>\n\n    <rect x=\"490\" y=\"76\" width=\"186\" height=\"58\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"500\" y=\"98\" font-weight=\"700\">4. Zone / Spec / Cert</text><text x=\"500\" y=\"116\" fill=\"var(--svg-muted)\">Regex + LLM Region Ground</text>\n\n    <rect x=\"698\" y=\"76\" width=\"198\" height=\"58\" rx=\"8\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/>\n    <text x=\"708\" y=\"98\" font-weight=\"700\" fill=\"var(--svg-accent)\">5. FieldValidatorRegistry</text><text x=\"708\" y=\"116\" fill=\"var(--svg-text)\">Valid? Indexed : NeedsReview</text>\n  </g>\n  <line x1=\"150\" y1=\"105\" x2=\"170\" y2=\"105\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr03)\"/>\n  <line x1=\"308\" y1=\"105\" x2=\"328\" y2=\"105\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr03)\"/>\n  <line x1=\"468\" y1=\"105\" x2=\"488\" y2=\"105\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr03)\"/>\n  <line x1=\"676\" y1=\"105\" x2=\"696\" y2=\"105\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr03)\"/>\n\n  <text x=\"24\" y=\"168\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">B. Lock Hierarchy Preventing 40P01 Deadlocks &amp; Stale Overwrites (M2-A9, M2-C5)</text>\n  <rect x=\"24\" y=\"182\" width=\"424\" height=\"148\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"206\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">Ingest / Reprocess Path</text>\n  <text x=\"40\" y=\"228\" font-size=\"11\" fill=\"var(--svg-muted)\">1. Parse, Classify, Extract, Embed IN MEMORY</text>\n  <text x=\"40\" y=\"248\" font-size=\"11\" fill=\"var(--svg-muted)\">2. AcquireRevisionLocksAsync (sorted ordinal keys):</text>\n  <text x=\"40\" y=\"266\" font-size=\"10\" font-family=\"monospace\" fill=\"var(--svg-accent)\">pg_advisory_xact_lock(hashtextextended(key, 0))</text>\n  <text x=\"40\" y=\"286\" font-size=\"11\" fill=\"var(--svg-muted)\">3. ReloadFreshAsync -> keep IsHumanCorrected fields</text>\n  <text x=\"40\" y=\"306\" font-size=\"11\" fill=\"var(--svg-muted)\">4. Rebuild chunks if human-corrected fields changed</text>\n\n  <rect x=\"472\" y=\"182\" width=\"424\" height=\"148\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"488\" y=\"206\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">Review Decision Path (POST /api/review/items/{id}/decision)</text>\n  <text x=\"488\" y=\"228\" font-size=\"11\" fill=\"var(--svg-muted)\">1. Lock old &amp; new identity keys FIRST (sorted ordinal)</text>\n  <text x=\"488\" y=\"248\" font-size=\"11\" fill=\"var(--svg-muted)\">2. ApplyHumanFieldCorrection (IsHumanCorrected = true)</text>\n  <text x=\"488\" y=\"268\" font-size=\"11\" fill=\"var(--svg-muted)\">3. GroupAndSyncRevisionAsync (recompute old + new groups)</text>\n  <text x=\"488\" y=\"288\" font-size=\"11\" fill=\"var(--svg-muted)\">4. DocumentChunkIndexingService -&gt; Decision X1 sync</text>\n  <text x=\"488\" y=\"308\" font-size=\"11\" fill=\"var(--svg-muted)\">5. Keep NeedsReview until HasOtherPendingAsync == false</text>\n\n  <rect x=\"24\" y=\"348\" width=\"872\" height=\"86\" rx=\"8\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"40\" y=\"372\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">Migration 0005: Deferrable Current-Revision Guard (ex_documents_single_current)</text>\n  <text x=\"40\" y=\"393\" font-size=\"11\" fill=\"var(--svg-text)\">EXCLUDE USING gist (revision_group_id WITH =) WHERE (is_current_revision AND revision_group_id IS NOT NULL) DEFERRABLE INITIALLY DEFERRED</text>\n  <text x=\"40\" y=\"414\" font-size=\"11\" fill=\"var(--svg-muted)\">Allows EF Core PK-ordered UPDATEs during revision flips inside a UoW while rejecting duplicate current revisions at COMMIT.</text>\n</svg>"
  },
  "svg-04-hybrid-router": {
    "title": "M3 and M9 Hybrid Retrieval, RRF k=60, ONNX Reranker and Multi-Index Router",
    "caption": "RuleAndLlmQueryRouter routes across docs, code, and api_specs branches, each ACL-pre-filtered in SQL and fused with rank-only RRF k=60.",
    "svg": "<svg viewBox=\"0 0 920 470\" role=\"img\" aria-labelledby=\"t04 d04\">\n  <title id=\"t04\">M3 and M9 Hybrid Retrieval, RRF k=60, ONNX Reranker and Multi-Index Router</title>\n  <desc id=\"d04\">RuleAndLlmQueryRouter routes across docs, code, and api_specs branches, each ACL-pre-filtered in SQL and fused with rank-only RRF k=60.</desc>\n  <defs>\n    <marker id=\"arr04\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-accent)\"/>\n    </marker>\n  </defs>\n  <rect x=\"8\" y=\"8\" width=\"904\" height=\"454\" rx=\"12\" fill=\"var(--svg-bg)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"24\" y=\"34\" font-size=\"15\" font-weight=\"700\" fill=\"var(--svg-text)\">M3/M9 Hybrid Retrieval: RuleAndLlmQueryRouter, SQL ACL Pre-Filter &amp; Rank-Only RRF (k=60)</text>\n\n  <rect x=\"24\" y=\"54\" width=\"240\" height=\"86\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"38\" y=\"76\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">1. RuleAndLlmQueryRouter</text>\n  <text x=\"38\" y=\"96\" font-size=\"11\" fill=\"var(--svg-text)\">1) Manual scopes override</text>\n  <text x=\"38\" y=\"112\" font-size=\"11\" fill=\"var(--svg-text)\">2) Deterministic rules / Structured</text>\n  <text x=\"38\" y=\"128\" font-size=\"11\" fill=\"var(--svg-muted)\">3) Optional LLM (OFF default)</text>\n\n  <rect x=\"292\" y=\"54\" width=\"286\" height=\"86\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"306\" y=\"76\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">2. Per-Profile Branches (Parallel)</text>\n  <text x=\"306\" y=\"96\" font-size=\"11\" fill=\"var(--svg-muted)\">docs (1024d) · code (768d) · api_specs (768d)</text>\n  <text x=\"306\" y=\"114\" font-size=\"11\" fill=\"var(--svg-text)\">SQL Pre-Filter FIRST:</text>\n  <text x=\"306\" y=\"130\" font-size=\"10\" font-family=\"monospace\" fill=\"var(--svg-accent)\">allowed_principals &amp;&amp; @principals</text>\n\n  <rect x=\"606\" y=\"54\" width=\"290\" height=\"86\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"620\" y=\"76\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">3. Intra-Profile Search + Rerank</text>\n  <text x=\"620\" y=\"96\" font-size=\"11\" fill=\"var(--svg-muted)\">SET LOCAL hnsw.iterative_scan=strict_order</text>\n  <text x=\"620\" y=\"112\" font-size=\"11\" fill=\"var(--svg-muted)\">+ FTS (tsvector GIN) -&gt; RRF k=60</text>\n  <text x=\"620\" y=\"128\" font-size=\"11\" fill=\"var(--svg-muted)\">+ OnnxCrossEncoderReranker (semaphore)</text>\n\n  <line x1=\"264\" y1=\"97\" x2=\"290\" y2=\"97\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr04)\"/>\n  <line x1=\"578\" y1=\"97\" x2=\"604\" y2=\"97\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr04)\"/>\n\n  <rect x=\"24\" y=\"164\" width=\"424\" height=\"128\" rx=\"8\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"188\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">Cross-Profile Rank-Only RRF (ADR-0013)</text>\n  <text x=\"40\" y=\"210\" font-size=\"11\" fill=\"var(--svg-muted)\">• Never compare raw cosine/reranker scores across embedding models</text>\n  <text x=\"40\" y=\"230\" font-size=\"11\" fill=\"var(--svg-text)\">• Rank-only fusion: score = sum(1 / (60 + rank))</text>\n  <text x=\"40\" y=\"250\" font-size=\"11\" fill=\"var(--svg-muted)\">• Tie-break: branch order, then ChunkId</text>\n  <text x=\"40\" y=\"270\" font-size=\"11\" fill=\"var(--svg-muted)\">• Failed branch is skipped with warning; fails only if all fail</text>\n\n  <rect x=\"472\" y=\"164\" width=\"424\" height=\"128\" rx=\"8\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"488\" y=\"188\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">AbstentionPolicy &amp; Structured Path (FR-RET-6)</text>\n  <text x=\"488\" y=\"210\" font-size=\"11\" fill=\"var(--svg-warn)\" font-weight=\"700\">• NEVER uses RRF score for abstention!</text>\n  <text x=\"488\" y=\"230\" font-size=\"11\" fill=\"var(--svg-muted)\">• Uses RerankerScore OR (VectorScore &amp;&amp; FtsScore &gt; 0)</text>\n  <text x=\"488\" y=\"250\" font-size=\"11\" fill=\"var(--svg-muted)\">• StructuredMetadataQuery: allow-listed Dapper SQL (no LLM SQL)</text>\n  <text x=\"488\" y=\"270\" font-size=\"11\" fill=\"var(--svg-muted)\">• GraphRAG (M10): ImpactIntent joins as 1 RRF list</text>\n\n  <rect x=\"24\" y=\"314\" width=\"872\" height=\"134\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"40\" y=\"338\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">4. PromptTokenBudgetAllocator (4096 Tokens) &amp; Nonce-Delimited Prompt Framing</text>\n  <rect x=\"40\" y=\"354\" width=\"190\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"50\" y=\"374\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">System + Framing</text><text x=\"50\" y=\"390\" font-size=\"10\" fill=\"var(--svg-muted)\">Trusted instructions</text>\n\n  <rect x=\"242\" y=\"354\" width=\"184\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"252\" y=\"374\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">Recent History</text><text x=\"252\" y=\"390\" font-size=\"10\" fill=\"var(--svg-muted)\">min(MaxHistory, avail/2)</text>\n\n  <rect x=\"438\" y=\"354\" width=\"278\" height=\"44\" rx=\"6\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"448\" y=\"374\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-accent)\">&lt;untrusted_source nonce=\"16hex\"&gt;</text><text x=\"448\" y=\"390\" font-size=\"10\" fill=\"var(--svg-text)\">Escapes &lt; to ‹ + escapes nonce</text>\n\n  <rect x=\"728\" y=\"354\" width=\"152\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"738\" y=\"374\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">Output Reserve</text><text x=\"738\" y=\"390\" font-size=\"10\" fill=\"var(--svg-muted)\">4096 total window</text>\n\n  <text x=\"40\" y=\"426\" font-size=\"11\" fill=\"var(--svg-muted)\">Live ACL Re-Verification: CompositeCitationAclVerifier re-checks chunk + GraphRAG edge ACLs on every history reload &amp; follow-up.</text>\n</svg>"
  },
  "svg-05-oidc-tools": {
    "title": "M4 OIDC PKCE S256 Token Flow and 401-403-404 Authorization",
    "caption": "Keycloak OIDC PKCE S256 login, JWT PassThrough or RFC 8693 token exchange, and 401/403/404 decision tree.",
    "svg": "<svg viewBox=\"0 0 920 460\" role=\"img\" aria-labelledby=\"t05 d05\">\n  <title id=\"t05\">M4 OIDC PKCE S256 Token Flow and 401-403-404 Authorization</title>\n  <desc id=\"d05\">Keycloak OIDC PKCE S256 login, JWT PassThrough or RFC 8693 token exchange, and 401/403/404 decision tree.</desc>\n  <defs>\n    <marker id=\"arr05\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-accent)\"/>\n    </marker>\n  </defs>\n  <rect x=\"8\" y=\"8\" width=\"904\" height=\"444\" rx=\"12\" fill=\"var(--svg-bg)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"24\" y=\"34\" font-size=\"15\" font-weight=\"700\" fill=\"var(--svg-text)\">M4 Identity &amp; Authorized Tools: PKCE S256 Flow &amp; 401 -&gt; 403 -&gt; 404 Gate</text>\n\n  <text x=\"24\" y=\"60\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">A. User-Delegated Token Flow (Zero Privileged Service Accounts)</text>\n  <g font-size=\"11\" fill=\"var(--svg-text)\">\n    <rect x=\"24\" y=\"74\" width=\"180\" height=\"62\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"36\" y=\"96\" font-weight=\"700\">Angular SPA</text>\n    <text x=\"36\" y=\"114\" fill=\"var(--svg-muted)\">PKCE S256 + fetch() SSE</text>\n    <text x=\"36\" y=\"128\" fill=\"var(--svg-muted)\">Authorization: Bearer</text>\n\n    <rect x=\"234\" y=\"74\" width=\"186\" height=\"62\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"246\" y=\"96\" font-weight=\"700\">Keycloak 26.1.4</text>\n    <text x=\"246\" y=\"114\" fill=\"var(--svg-muted)\">hemou realm · aud=hemou-api</text>\n    <text x=\"246\" y=\"128\" fill=\"var(--svg-muted)\">Role-gated scopeMappings</text>\n\n    <rect x=\"450\" y=\"74\" width=\"210\" height=\"62\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-accent)\"/>\n    <text x=\"462\" y=\"96\" font-weight=\"700\" fill=\"var(--svg-accent)\">Hemou.Api + Workflow</text>\n    <text x=\"462\" y=\"114\" fill=\"var(--svg-muted)\">Read-only · Pure-BCL validator</text>\n    <text x=\"462\" y=\"128\" fill=\"var(--svg-muted)\">SlidingWindowRateLimiter</text>\n\n    <rect x=\"690\" y=\"74\" width=\"206\" height=\"62\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"702\" y=\"96\" font-weight=\"700\">Hemou.MockInternalApi</text>\n    <text x=\"702\" y=\"114\" fill=\"var(--svg-muted)\">PassThrough OR RFC 8693</text>\n    <text x=\"702\" y=\"128\" fill=\"var(--svg-muted)\">Validates aud + scope claim</text>\n  </g>\n  <line x1=\"204\" y1=\"105\" x2=\"232\" y2=\"105\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr05)\"/>\n  <line x1=\"420\" y1=\"105\" x2=\"448\" y2=\"105\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr05)\"/>\n  <line x1=\"660\" y1=\"105\" x2=\"688\" y2=\"105\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr05)\"/>\n\n  <text x=\"24\" y=\"172\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">B. Endpoint Authorization Decision Tree (401 -&gt; 403 -&gt; 404 Existence-Leak Prevention)</text>\n  <g font-size=\"11\" fill=\"var(--svg-text)\">\n    <rect x=\"24\" y=\"190\" width=\"150\" height=\"54\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"36\" y=\"213\" font-weight=\"700\">HTTP Request</text><text x=\"36\" y=\"230\" fill=\"var(--svg-muted)\">/api/* (except /health*)</text>\n\n    <rect x=\"206\" y=\"190\" width=\"176\" height=\"54\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"218\" y=\"213\" font-weight=\"700\">1. Valid Bearer JWT?</text><text x=\"218\" y=\"230\" fill=\"var(--svg-muted)\">iss, aud, sig, exp</text>\n\n    <rect x=\"414\" y=\"190\" width=\"194\" height=\"54\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"426\" y=\"213\" font-weight=\"700\">2. Role Policy Satisfied?</text><text x=\"426\" y=\"230\" fill=\"var(--svg-muted)\">Reader/Eng/DocCtrl/Appr/Admin</text>\n\n    <rect x=\"640\" y=\"190\" width=\"256\" height=\"54\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"652\" y=\"213\" font-weight=\"700\">3. Object ACL / Owner Check?</text><text x=\"652\" y=\"230\" fill=\"var(--svg-muted)\">No Admin bypass on doc reads (LA-10)</text>\n\n    <rect x=\"218\" y=\"280\" width=\"152\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-danger)\"/>\n    <text x=\"234\" y=\"306\" font-weight=\"700\" fill=\"var(--svg-danger)\">No -&gt; 401 Unauthorized</text>\n\n    <rect x=\"434\" y=\"280\" width=\"154\" height=\"44\" rx=\"6\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-warn)\"/>\n    <text x=\"450\" y=\"306\" font-weight=\"700\" fill=\"var(--svg-warn)\">No -&gt; 403 Forbidden</text>\n\n    <rect x=\"640\" y=\"280\" width=\"256\" height=\"54\" rx=\"6\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-accent)\"/>\n    <text x=\"652\" y=\"302\" font-weight=\"700\" fill=\"var(--svg-accent)\">No -&gt; 404 Not Found (Docs/Conv/Contracts)</text>\n    <text x=\"652\" y=\"320\" fill=\"var(--svg-muted)\">Job GET returns 403; Pass -&gt; 200 / SSE</text>\n  </g>\n  <line x1=\"174\" y1=\"217\" x2=\"204\" y2=\"217\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr05)\"/>\n  <line x1=\"382\" y1=\"217\" x2=\"412\" y2=\"217\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr05)\"/>\n  <line x1=\"608\" y1=\"217\" x2=\"638\" y2=\"217\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr05)\"/>\n  <line x1=\"294\" y1=\"244\" x2=\"294\" y2=\"278\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr05)\"/>\n  <line x1=\"511\" y1=\"244\" x2=\"511\" y2=\"278\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr05)\"/>\n  <line x1=\"768\" y1=\"244\" x2=\"768\" y2=\"278\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr05)\"/>\n\n  <rect x=\"24\" y=\"356\" width=\"872\" height=\"80\" rx=\"8\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"380\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">M4 Security &amp; Persistence Highlights</text>\n  <text x=\"40\" y=\"400\" font-size=\"11\" fill=\"var(--svg-muted)\">• 0007: created_by + target_document_id + SingleDocument concurrent upload index | 0008: acl_overridden* audit columns</text>\n  <text x=\"40\" y=\"420\" font-size=\"11\" fill=\"var(--svg-muted)\">• Tool outputs wrapped in nonce &lt;untrusted_source&gt; delimiters; GET /api/knowledge/documents/{id}/chunks requires Admin + ACL</text>\n</svg>"
  },
  "svg-06-workflow-approvals": {
    "title": "M5 Approval State Machine and Zero-Token Crash Recovery",
    "caption": "ApprovalRequest 8-state machine with CAS TryClaimAsync, ETag concurrency, idempotency_key, and AwaitingReauthorization recovery.",
    "svg": "<svg viewBox=\"0 0 920 460\" role=\"img\" aria-labelledby=\"t06 d06\">\n  <title id=\"t06\">M5 Approval State Machine and Zero-Token Crash Recovery</title>\n  <desc id=\"d06\">ApprovalRequest 8-state machine with CAS TryClaimAsync, ETag concurrency, idempotency_key, and AwaitingReauthorization recovery.</desc>\n  <defs>\n    <marker id=\"arr06\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-accent)\"/>\n    </marker>\n  </defs>\n  <rect x=\"8\" y=\"8\" width=\"904\" height=\"444\" rx=\"12\" fill=\"var(--svg-bg)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"24\" y=\"34\" font-size=\"15\" font-weight=\"700\" fill=\"var(--svg-text)\">M5 Workflows &amp; Approvals: State Machine, CAS Claim &amp; Zero-Token Crash Recovery</text>\n\n  <g font-size=\"11\" fill=\"var(--svg-text)\">\n    <rect x=\"24\" y=\"64\" width=\"166\" height=\"58\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-accent)\"/>\n    <text x=\"36\" y=\"88\" font-weight=\"700\" fill=\"var(--svg-accent)\">Pending</text>\n    <text x=\"36\" y=\"106\" fill=\"var(--svg-muted)\">AF RequestPort pause</text>\n\n    <rect x=\"234\" y=\"64\" width=\"204\" height=\"58\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"246\" y=\"88\" font-weight=\"700\">DispatchPending</text>\n    <text x=\"246\" y=\"106\" fill=\"var(--svg-muted)\">TryClaimAsync CAS + row_version</text>\n\n    <rect x=\"492\" y=\"64\" width=\"174\" height=\"58\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-ok)\"/>\n    <text x=\"504\" y=\"88\" font-weight=\"700\" fill=\"var(--svg-ok)\">Executed</text>\n    <text x=\"504\" y=\"106\" fill=\"var(--svg-muted)\">Idempotent Mock write 2xx</text>\n\n    <rect x=\"706\" y=\"64\" width=\"190\" height=\"58\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-danger)\"/>\n    <text x=\"718\" y=\"88\" font-weight=\"700\" fill=\"var(--svg-danger)\">Failed / Rejected / Expired</text>\n    <text x=\"718\" y=\"106\" fill=\"var(--svg-muted)\">Terminal non-executed states</text>\n\n    <rect x=\"234\" y=\"170\" width=\"204\" height=\"64\" rx=\"8\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-warn)\"/>\n    <text x=\"246\" y=\"194\" font-weight=\"700\" fill=\"var(--svg-warn)\">ReconfirmationRequired</text>\n    <text x=\"246\" y=\"212\" fill=\"var(--svg-muted)\">412 ETag drift / EditAndApprove</text>\n    <text x=\"246\" y=\"226\" fill=\"var(--svg-muted)\">Refreshes payload_hash + diff</text>\n\n    <rect x=\"492\" y=\"170\" width=\"234\" height=\"64\" rx=\"8\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/>\n    <text x=\"504\" y=\"194\" font-weight=\"700\" fill=\"var(--svg-accent)\">AwaitingReauthorization</text>\n    <text x=\"504\" y=\"212\" fill=\"var(--svg-text)\">Startup recovery (M5-A4): NEVER</text>\n    <text x=\"504\" y=\"226\" fill=\"var(--svg-text)\">auto-dispatches (0 tokens stored)</text>\n  </g>\n\n  <line x1=\"190\" y1=\"93\" x2=\"232\" y2=\"93\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr06)\"/>\n  <line x1=\"438\" y1=\"93\" x2=\"490\" y2=\"93\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr06)\"/>\n  <line x1=\"336\" y1=\"122\" x2=\"336\" y2=\"168\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr06)\"/>\n  <line x1=\"438\" y1=\"112\" x2=\"540\" y2=\"168\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr06)\"/>\n  <line x1=\"492\" y1=\"190\" x2=\"438\" y2=\"108\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr06)\"/>\n  <line x1=\"107\" y1=\"122\" x2=\"760\" y2=\"122\" stroke=\"var(--svg-border)\" stroke-dasharray=\"4 4\"/>\n\n  <rect x=\"24\" y=\"262\" width=\"872\" height=\"176\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"286\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">Key Security &amp; Recovery Invariants (Migration 0009 + ADR-0009)</text>\n  <text x=\"40\" y=\"310\" font-size=\"11\" fill=\"var(--svg-text)\">1. Zero Persisted Tokens: serialized_agent_state JSONB denylists bearer/refresh tokens; WorkflowStartupRecoveryHostedService moves</text>\n  <text x=\"56\" y=\"328\" font-size=\"11\" fill=\"var(--svg-muted)\">in-flight DispatchPending -&gt; AwaitingReauthorization and uses dispatch_attempted_at to block first dispatch past expires_at.</text>\n  <text x=\"40\" y=\"352\" font-size=\"11\" fill=\"var(--svg-text)\">2. Separation of Duties &amp; Authz: Approver != Requester + Approver role + write scope + document ACL on involved_document_ids[].</text>\n  <text x=\"40\" y=\"376\" font-size=\"11\" fill=\"var(--svg-text)\">3. Stale Confirmation Guard (M5-A16): Decisions bind ExpectedRowVersion &amp; ExpectedPayloadHash (409 workflow.stale_confirmation).</text>\n  <text x=\"40\" y=\"400\" font-size=\"11\" fill=\"var(--svg-text)\">4. Exactly-Once Execution: uq_approval_requests_idempotency_key + If-Match ETag \"v{n}\" (428 missing / 412 stale) in MockInternalApi.</text>\n  <text x=\"40\" y=\"424\" font-size=\"11\" fill=\"var(--svg-muted)\">5. Real-Time UI: InMemoryApprovalEventBroadcaster pushes SSE events with 256-event Last-Event-ID replay buffer.</text>\n</svg>"
  },
  "svg-07-outbox-audit-dsr": {
    "title": "M6 Transactional Outbox, Hash-Chained Audit and M11 AuditPayloadTombstoned DSR",
    "caption": "OutboxUnitOfWorkDecorator flushes events atomically, AuditOutboxConsumer appends hash-chained rows under pg_advisory_xact_lock, and M11 DSR tombstones payloads via AuditPayloadTombstoned without breaking chain verification.",
    "svg": "<svg viewBox=\"0 0 920 460\" role=\"img\" aria-labelledby=\"t07 d07\">\n  <title id=\"t07\">M6 Transactional Outbox, Hash-Chained Audit and M11 AuditPayloadTombstoned DSR</title>\n  <desc id=\"d07\">OutboxUnitOfWorkDecorator flushes events atomically, AuditOutboxConsumer appends hash-chained rows under pg_advisory_xact_lock, and M11 DSR tombstones payloads via AuditPayloadTombstoned without breaking chain verification.</desc>\n  <defs>\n    <marker id=\"arr07\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-accent)\"/>\n    </marker>\n  </defs>\n  <rect x=\"8\" y=\"8\" width=\"904\" height=\"444\" rx=\"12\" fill=\"var(--svg-bg)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"24\" y=\"34\" font-size=\"15\" font-weight=\"700\" fill=\"var(--svg-text)\">M6 Transactional Outbox, Append-Only Hash Chain &amp; M11 AuditPayloadTombstoned DSR</text>\n\n  <g font-size=\"11\" fill=\"var(--svg-text)\">\n    <rect x=\"24\" y=\"56\" width=\"212\" height=\"92\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-accent)\"/>\n    <text x=\"36\" y=\"78\" font-weight=\"700\" fill=\"var(--svg-accent)\">1. OutboxUnitOfWorkDecorator</text>\n    <text x=\"36\" y=\"98\" fill=\"var(--svg-muted)\">Same NpgsqlTransaction:</text>\n    <text x=\"36\" y=\"114\" fill=\"var(--svg-muted)\">Writes domain state + inserts</text>\n    <text x=\"36\" y=\"130\" fill=\"var(--svg-muted)\">hemou_meta.outbox_messages</text>\n\n    <rect x=\"268\" y=\"56\" width=\"196\" height=\"92\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"280\" y=\"78\" font-weight=\"700\">2. OutboxDispatcherService</text>\n    <text x=\"280\" y=\"98\" fill=\"var(--svg-muted)\">FOR UPDATE SKIP LOCKED</text>\n    <text x=\"280\" y=\"114\" fill=\"var(--svg-muted)\">Batch lease claim_token</text>\n    <text x=\"280\" y=\"130\" fill=\"var(--svg-muted)\">Partial index unprocessed</text>\n\n    <rect x=\"496\" y=\"56\" width=\"400\" height=\"92\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"508\" y=\"78\" font-weight=\"700\">3. AuditOutboxConsumer (ChainAdvisoryLockKey 600001001)</text>\n    <text x=\"508\" y=\"98\" fill=\"var(--svg-muted)\">Dedupe: hemou_meta.outbox_consumer_dedupe (consumer_name, event_id)</text>\n    <text x=\"508\" y=\"114\" fill=\"var(--svg-text)\">Contiguous seq = head + 1 (not BIGSERIAL) from genesis seq 0</text>\n    <text x=\"508\" y=\"130\" fill=\"var(--svg-muted)\">Triggers block UPDATE / DELETE / TRUNCATE on audit.audit_entries</text>\n  </g>\n  <line x1=\"236\" y1=\"102\" x2=\"266\" y2=\"102\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr07)\"/>\n  <line x1=\"464\" y1=\"102\" x2=\"494\" y2=\"102\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr07)\"/>\n\n  <rect x=\"24\" y=\"170\" width=\"872\" height=\"94\" rx=\"8\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"194\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">Split Append-Only Header vs. Retention-Managed Payload (Migration 0010)</text>\n  <text x=\"40\" y=\"216\" font-size=\"11\" fill=\"var(--svg-accent)\" font-family=\"monospace\">audit.audit_entries (immutable): sequence_number PK, actor_principal, action_type, payload_digest, prev_hash, entry_hash</text>\n  <text x=\"40\" y=\"236\" font-size=\"11\" fill=\"var(--svg-muted)\">Linked 1:1 (NO ACTION FK) -&gt; audit.audit_payloads: redacted_payload_json, expires_at (purged by AuditRetentionWorker -&gt; RetentionPayloadPurged)</text>\n  <text x=\"40\" y=\"254\" font-size=\"11\" fill=\"var(--svg-muted)\">EntryHash = SHA-256(prev_hash + canonical metadata + payload_digest + timestamp + sequence) =&gt; VerifyAuditChain stays intact forever.</text>\n\n  <rect x=\"24\" y=\"284\" width=\"872\" height=\"154\" rx=\"8\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"40\" y=\"308\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">M11 GDPR DSR Reconciliation (Migration 0020 + UserDataDeletionRequestedV1)</text>\n  <text x=\"40\" y=\"330\" font-size=\"11\" fill=\"var(--svg-text)\">• identity.data_subject_requests tracks Export / Delete lifecycle (completed_steps: conversation, workflow, knowledge, audit).</text>\n  <text x=\"40\" y=\"350\" font-size=\"11\" fill=\"var(--svg-text)\">• Conversation: deletes user sessions/feedback · Workflow: deletes non-evidential runs or pseudonymizes retained actor</text>\n  <text x=\"40\" y=\"370\" font-size=\"11\" fill=\"var(--svg-text)\">• Knowledge + Retrieval (X1): redacts PII-tagged extracted fields &amp; search projections; sole ACL grant -&gt; dsr-erased:*</text>\n  <text x=\"40\" y=\"390\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-accent)\">• AuditDsrDeletionOutboxConsumer: deletes matching audit.audit_payloads &amp; appends \"AuditPayloadTombstoned\" chain entry!</text>\n  <text x=\"40\" y=\"410\" font-size=\"11\" fill=\"var(--svg-muted)\">  Hash chain never breaks because audit.audit_entries headers &amp; payload_digest are untouched; VerifyAuditChain remains 100% valid.</text>\n</svg>"
  },
  "svg-08-parseworker": {
    "title": "M7 Hemou.ParseWorker Process Sandbox and ArchiveLineageBudget",
    "caption": "Out-of-process subprocess isolation for Office, CSV, HTML, EML, and ZIP parsing with memory/time/temp quotas and ArchiveLineageBudget.",
    "svg": "<svg viewBox=\"0 0 920 440\" role=\"img\" aria-labelledby=\"t08 d08\">\n  <title id=\"t08\">M7 Hemou.ParseWorker Process Sandbox and ArchiveLineageBudget</title>\n  <desc id=\"d08\">Out-of-process subprocess isolation for Office, CSV, HTML, EML, and ZIP parsing with memory/time/temp quotas and ArchiveLineageBudget.</desc>\n  <defs>\n    <marker id=\"arr08\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-accent)\"/>\n    </marker>\n  </defs>\n  <rect x=\"8\" y=\"8\" width=\"904\" height=\"424\" rx=\"12\" fill=\"var(--svg-bg)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"24\" y=\"34\" font-size=\"15\" font-weight=\"700\" fill=\"var(--svg-text)\">M7 Hemou.ParseWorker Subprocess Sandbox &amp; ArchiveLineageBudget (ADR-0011)</text>\n\n  <rect x=\"24\" y=\"56\" width=\"330\" height=\"218\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"80\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">Hemou.Api Process (Parent Host)</text>\n  <text x=\"40\" y=\"102\" font-size=\"11\" fill=\"var(--svg-muted)\">• Spawns isolated child per untrusted document</text>\n  <text x=\"40\" y=\"122\" font-size=\"11\" fill=\"var(--svg-muted)\">• Writes input to /tmp tmpfs (noexec, nosuid)</text>\n  <text x=\"40\" y=\"142\" font-size=\"11\" fill=\"var(--svg-muted)\">• Passes ParseWorkerRequest JSON on stdin</text>\n  <text x=\"40\" y=\"162\" font-size=\"11\" fill=\"var(--svg-muted)\">• Enforces wall-clock timeout -&gt; Kill(entireTree)</text>\n  <text x=\"40\" y=\"182\" font-size=\"11\" fill=\"var(--svg-muted)\">• Reads stdout JSON ParseWorkerResponse</text>\n  <text x=\"40\" y=\"204\" font-size=\"11\" fill=\"var(--svg-accent)\" font-weight=\"700\">• Tracks ArchiveLineageBudget across tree:</text>\n  <text x=\"52\" y=\"222\" font-size=\"11\" fill=\"var(--svg-text)\">CumulativeEntryCount + CumulativeUncompressedBytes</text>\n  <text x=\"52\" y=\"240\" font-size=\"11\" fill=\"var(--svg-muted)\">Max nesting depth + ZIP-slip path canonicalization</text>\n  <text x=\"52\" y=\"258\" font-size=\"11\" fill=\"var(--svg-muted)\">parent_document_id (0013) + recursive ancestor ACL</text>\n\n  <rect x=\"422\" y=\"56\" width=\"474\" height=\"218\" rx=\"8\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"438\" y=\"80\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">Hemou.ParseWorker (Isolated Ephemeral Subprocess)</text>\n  <text x=\"438\" y=\"102\" font-size=\"11\" fill=\"var(--svg-text)\">• Strict Process Sandbox Limits (admin_settings / Options):</text>\n  <text x=\"452\" y=\"120\" font-size=\"11\" fill=\"var(--svg-muted)\">WorkerTimeoutSeconds (60s) · WorkerMemoryMb (512 MB)</text>\n  <text x=\"452\" y=\"138\" font-size=\"11\" fill=\"var(--svg-muted)\">TempStorageQuotaMb · Zero DB/Network/Secret access</text>\n  <text x=\"438\" y=\"162\" font-size=\"11\" fill=\"var(--svg-text)\">• Permissive Parsers (Zero AGPL/MPL; .msg kept at L0):</text>\n  <text x=\"452\" y=\"180\" font-size=\"11\" fill=\"var(--svg-muted)\">DocxParser · XlsxParser · PptxParser (OpenXml + OfficeZipBudgetGuard)</text>\n  <text x=\"452\" y=\"198\" font-size=\"11\" fill=\"var(--svg-muted)\">DelimitedTextParser (CSV/TSV) · StructuredDataParser (JSON/XML)</text>\n  <text x=\"452\" y=\"216\" font-size=\"11\" fill=\"var(--svg-muted)\">HtmlParser (script/style strip) · EmailParser (.eml) · ZipArchiveHandler</text>\n  <text x=\"438\" y=\"242\" font-size=\"11\" fill=\"var(--svg-ok)\" font-weight=\"700\">• Crash/OOM/Hang in child never crashes Hemou.Api host!</text>\n  <text x=\"438\" y=\"260\" font-size=\"11\" fill=\"var(--svg-muted)\">• Poison jobs retry up to MaxJobRetries -&gt; DeadLettered (0013)</text>\n\n  <line x1=\"354\" y1=\"128\" x2=\"420\" y2=\"128\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr08)\"/>\n  <line x1=\"420\" y1=\"184\" x2=\"356\" y2=\"184\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr08)\"/>\n\n  <rect x=\"24\" y=\"294\" width=\"872\" height=\"122\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"318\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">Optional OCR &amp; Provider Resilience (M7)</text>\n  <text x=\"40\" y=\"340\" font-size=\"11\" fill=\"var(--svg-muted)\">• Scanned/image PDFs route to TesseractHttp OCR service (hemou-ocr, MIT) when admin_settings.ocr_enabled = true.</text>\n  <text x=\"40\" y=\"360\" font-size=\"11\" fill=\"var(--svg-muted)\">• Polly v8 resilience pipelines wrap AI &amp; OCR clients (timeout, exponential backoff + jitter, circuit breaker, semaphore caps).</text>\n  <text x=\"40\" y=\"380\" font-size=\"11\" fill=\"var(--svg-muted)\">• Upload security: magic-byte verification, SVG/HTML script sanitization, RFC 5987 safe download headers, no raw stack traces.</text>\n  <text x=\"40\" y=\"400\" font-size=\"11\" fill=\"var(--svg-muted)\">• Child documents inherit parent ACLs, and every read verifies all ancestors via WITH RECURSIVE CTE.</text>\n</svg>"
  },
  "svg-09-service-graph": {
    "title": "M10 Service Graph WITH RECURSIVE and Per-Hop SQL ACL",
    "caption": "Canonical service_nodes, repository-scoped node_assertions, graph_edges, graph_slices tombstone, and bounded WITH RECURSIVE traversal with per-hop ACL.",
    "svg": "<svg viewBox=\"0 0 920 450\" role=\"img\" aria-labelledby=\"t09 d09\">\n  <title id=\"t09\">M10 Service Graph WITH RECURSIVE and Per-Hop SQL ACL</title>\n  <desc id=\"d09\">Canonical service_nodes, repository-scoped node_assertions, graph_edges, graph_slices tombstone, and bounded WITH RECURSIVE traversal with per-hop ACL.</desc>\n  <defs>\n    <marker id=\"arr09\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-accent)\"/>\n    </marker>\n  </defs>\n  <rect x=\"8\" y=\"8\" width=\"904\" height=\"434\" rx=\"12\" fill=\"var(--svg-bg)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"24\" y=\"34\" font-size=\"15\" font-weight=\"700\" fill=\"var(--svg-text)\">M10 Service Dependency Graph: RepositoryGraphSlice, WITH RECURSIVE &amp; Per-Hop ACL</text>\n\n  <g font-size=\"11\" fill=\"var(--svg-text)\">\n    <rect x=\"24\" y=\"54\" width=\"276\" height=\"122\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"38\" y=\"76\" font-weight=\"700\" fill=\"var(--svg-accent)\">1. Canonical Identity + Repo Slices</text>\n    <text x=\"38\" y=\"96\" fill=\"var(--svg-muted)\">• service_nodes: canonical_key PK/UQ</text>\n    <text x=\"38\" y=\"114\" fill=\"var(--svg-muted)\">• node_assertions: per-repo facts + provenance</text>\n    <text x=\"38\" y=\"132\" fill=\"var(--svg-muted)\">• graph_edges: from -&gt; to (no self-loop)</text>\n    <text x=\"38\" y=\"150\" fill=\"var(--svg-muted)\">• graph_slices: acl_version + is_deleted</text>\n    <text x=\"38\" y=\"166\" fill=\"var(--svg-muted)\">  (under pg_advisory_xact_lock per repo)</text>\n\n    <rect x=\"322\" y=\"54\" width=\"280\" height=\"122\" rx=\"8\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/>\n    <text x=\"336\" y=\"76\" font-weight=\"700\" fill=\"var(--svg-accent)\">2. Bounded WITH RECURSIVE (SQL)</text>\n    <text x=\"336\" y=\"96\" fill=\"var(--svg-text)\">• Depth clamp &lt;= MaxTraversalDepth (4)</text>\n    <text x=\"336\" y=\"114\" fill=\"var(--svg-text)\">• MaxExpandedNodes (200) / Edges (500)</text>\n    <text x=\"336\" y=\"132\" fill=\"var(--svg-text)\">• Cycle stop via path UUID array</text>\n    <text x=\"336\" y=\"150\" fill=\"var(--svg-text)\">• statement_timeout 2s (SQLSTATE 57014)</text>\n    <text x=\"336\" y=\"166\" fill=\"var(--svg-muted)\">• Upstream impact or Both directions</text>\n\n    <rect x=\"624\" y=\"54\" width=\"272\" height=\"122\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-ok)\"/>\n    <text x=\"638\" y=\"76\" font-weight=\"700\" fill=\"var(--svg-ok)\">3. Per-Hop ACL Enforcement</text>\n    <text x=\"638\" y=\"96\" fill=\"var(--svg-text)\">Every hop must satisfy ALL 3:</text>\n    <text x=\"638\" y=\"114\" fill=\"var(--svg-muted)\">1) edge.allowed_principals &amp;&amp; caller</text>\n    <text x=\"638\" y=\"132\" fill=\"var(--svg-muted)\">2) owning repo live ACL admits caller</text>\n    <text x=\"638\" y=\"150\" fill=\"var(--svg-muted)\">3) target node has authorized assertion</text>\n    <text x=\"638\" y=\"166\" fill=\"var(--svg-warn)\">Unauthorized node STOPS walk (404!)</text>\n  </g>\n  <line x1=\"300\" y1=\"115\" x2=\"320\" y2=\"115\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr09)\"/>\n  <line x1=\"602\" y1=\"115\" x2=\"622\" y2=\"115\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr09)\"/>\n\n  <rect x=\"24\" y=\"198\" width=\"872\" height=\"132\" rx=\"8\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"222\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">Example Blast-Radius Walk (US-7: \"What breaks if OrderPlaced changes?\")</text>\n\n  <rect x=\"44\" y=\"242\" width=\"154\" height=\"52\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"54\" y=\"264\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-accent)\">billing-worker</text>\n  <text x=\"54\" y=\"282\" font-size=\"10\" fill=\"var(--svg-muted)\">Consumes (declared)</text>\n\n  <rect x=\"246\" y=\"242\" width=\"166\" height=\"52\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"256\" y=\"264\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-text)\">orders.placed (Kafka)</text>\n  <text x=\"256\" y=\"282\" font-size=\"10\" fill=\"var(--svg-muted)\">Channel</text>\n\n  <rect x=\"460\" y=\"242\" width=\"184\" height=\"52\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"470\" y=\"264\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-accent)\">OrderPlaced (Seed)</text>\n  <text x=\"470\" y=\"282\" font-size=\"10\" fill=\"var(--svg-muted)\">EventMessage / Schema</text>\n\n  <rect x=\"692\" y=\"242\" width=\"184\" height=\"52\" rx=\"6\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-danger)\" stroke-dasharray=\"4 3\"/>\n  <text x=\"702\" y=\"264\" font-size=\"11\" font-weight=\"700\" fill=\"var(--svg-danger)\">secret-audit-svc</text>\n  <text x=\"702\" y=\"282\" font-size=\"10\" fill=\"var(--svg-muted)\">No caller ACL -&gt; Blocked</text>\n\n  <line x1=\"198\" y1=\"268\" x2=\"244\" y2=\"268\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr09)\"/>\n  <line x1=\"412\" y1=\"268\" x2=\"458\" y2=\"268\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr09)\"/>\n  <line x1=\"692\" y1=\"268\" x2=\"646\" y2=\"268\" stroke=\"var(--svg-danger)\" stroke-width=\"2\" stroke-dasharray=\"4 3\"/>\n\n  <rect x=\"24\" y=\"348\" width=\"872\" height=\"80\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"372\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">GraphRAG Integration (ADR-0014 — Live IServiceGraphReadService, Zero Graph Copy in Retrieval)</text>\n  <text x=\"40\" y=\"392\" font-size=\"11\" fill=\"var(--svg-text)\">• ImpactIntent -&gt; GraphRagExpander expands exact authorized seed -&gt; commit-pinned edge evidence fused via rank-only RRF (k=60).</text>\n  <text x=\"40\" y=\"410\" font-size=\"11\" fill=\"var(--svg-muted)\">• Wrapped in nonce-delimited &lt;service_graph_impact&gt;; framed as \"potentially affected services within the indexed snapshot visible to you\".</text>\n</svg>"
  },
  "svg-10-prod-topology": {
    "title": "M11 Production Single-VM Topology",
    "caption": "Single-VM Docker Compose production overlay with non-root Caddy TLS proxy, Hemou.Api, ParseWorker subprocess, managed PostgreSQL, SeaweedFS, external OIDC, Ollama, and internal observability.",
    "svg": "<svg viewBox=\"0 0 920 470\" role=\"img\" aria-labelledby=\"t10 d10\">\n  <title id=\"t10\">M11 Production Single-VM Topology</title>\n  <desc id=\"d10\">Single-VM Docker Compose production overlay with non-root Caddy TLS proxy, Hemou.Api, ParseWorker subprocess, managed PostgreSQL, SeaweedFS, external OIDC, Ollama, and internal observability.</desc>\n  <defs>\n    <marker id=\"arr10\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-accent)\"/>\n    </marker>\n  </defs>\n  <rect x=\"8\" y=\"8\" width=\"904\" height=\"454\" rx=\"12\" fill=\"var(--svg-bg)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"24\" y=\"34\" font-size=\"15\" font-weight=\"700\" fill=\"var(--svg-text)\">M11 Production Single-VM Topology (docker-compose.yml + docker-compose.prod.yml)</text>\n\n  <rect x=\"24\" y=\"54\" width=\"160\" height=\"90\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"36\" y=\"76\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">Browser / Users</text>\n  <text x=\"36\" y=\"96\" font-size=\"11\" fill=\"var(--svg-muted)\">HTTPS :443 / :80</text>\n  <text x=\"36\" y=\"114\" font-size=\"11\" fill=\"var(--svg-muted)\">OIDC PKCE S256</text>\n  <text x=\"36\" y=\"132\" font-size=\"11\" fill=\"var(--svg-muted)\">TLS 1.2/1.3 + HSTS</text>\n\n  <rect x=\"218\" y=\"54\" width=\"212\" height=\"90\" rx=\"8\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"230\" y=\"76\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">hemou-caddy (UID 1000)</text>\n  <text x=\"230\" y=\"96\" font-size=\"11\" fill=\"var(--svg-text)\">ONLY public host ports (80/443)</text>\n  <text x=\"230\" y=\"114\" font-size=\"11\" fill=\"var(--svg-muted)\">cap_drop ALL · read_only</text>\n  <text x=\"230\" y=\"132\" font-size=\"11\" fill=\"var(--svg-muted)\">Routes /api/* -&gt; api, /* -&gt; web</text>\n\n  <rect x=\"464\" y=\"54\" width=\"206\" height=\"90\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"476\" y=\"76\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">hemou-web (UID 101)</text>\n  <text x=\"476\" y=\"96\" font-size=\"11\" fill=\"var(--svg-muted)\">nginx-unprivileged :8080</text>\n  <text x=\"476\" y=\"114\" font-size=\"11\" fill=\"var(--svg-muted)\">Angular 21 + local pdf.js</text>\n  <text x=\"476\" y=\"132\" font-size=\"11\" fill=\"var(--svg-muted)\">Zero CDN / external URLs</text>\n\n  <rect x=\"698\" y=\"54\" width=\"198\" height=\"90\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"710\" y=\"76\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">External HTTPS OIDC</text>\n  <text x=\"710\" y=\"96\" font-size=\"11\" fill=\"var(--svg-muted)\">Keycloak (external in prod;</text>\n  <text x=\"710\" y=\"114\" font-size=\"11\" fill=\"var(--svg-muted)\">26.1.4 bundled in local)</text>\n  <text x=\"710\" y=\"132\" font-size=\"11\" fill=\"var(--svg-muted)\">RequireHttpsMetadata=true</text>\n\n  <line x1=\"184\" y1=\"99\" x2=\"216\" y2=\"99\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr10)\"/>\n  <line x1=\"430\" y1=\"99\" x2=\"462\" y2=\"99\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr10)\"/>\n\n  <rect x=\"24\" y=\"168\" width=\"424\" height=\"148\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"40\" y=\"192\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">hemou-api (UID 1654, read_only, cap_drop ALL, /tmp tmpfs)</text>\n  <text x=\"40\" y=\"214\" font-size=\"11\" fill=\"var(--svg-text)\">• Hosts Minimal APIs + IngestionWorker + OutboxDispatcher + DsrRetentionWorker</text>\n  <text x=\"40\" y=\"234\" font-size=\"11\" fill=\"var(--svg-text)\">• Spawns ephemeral Hemou.ParseWorker subprocesses in /tmp (noexec, nosuid)</text>\n  <text x=\"40\" y=\"254\" font-size=\"11\" fill=\"var(--svg-muted)\">• ProductionConfigStartupValidator + DatabasePreflightChecker + PreMigrationBackupGate</text>\n  <text x=\"40\" y=\"274\" font-size=\"11\" fill=\"var(--svg-muted)\">• RunMigrationsOnStartup=false default; backup marker max age 60m</text>\n  <text x=\"40\" y=\"294\" font-size=\"11\" fill=\"var(--svg-muted)\">• Paired with mock-internal-api (UID 1654) for delegated workflow tools</text>\n\n  <rect x=\"472\" y=\"168\" width=\"424\" height=\"148\" rx=\"8\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"488\" y=\"192\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">State, Storage &amp; Local AI Backends</text>\n  <text x=\"488\" y=\"214\" font-size=\"11\" fill=\"var(--svg-text)\">• Managed PostgreSQL 17 + pgvector (SSL Mode=VerifyFull in prod)</text>\n  <text x=\"488\" y=\"234\" font-size=\"11\" fill=\"var(--svg-text)\">• SeaweedFS S3 (Apache-2.0, --profile s3) or LocalFS /app/data/blobs</text>\n  <text x=\"488\" y=\"254\" font-size=\"11\" fill=\"var(--svg-text)\">• Ollama 0.40.18 (--profile local-ai, 3500m mem, KV q8_0, flash attn)</text>\n  <text x=\"488\" y=\"274\" font-size=\"11\" fill=\"var(--svg-muted)\">• Tesseract OCR (--profile ocr) · Code snapshots volume</text>\n  <text x=\"488\" y=\"294\" font-size=\"11\" fill=\"var(--svg-muted)\">• Note: zero Grafana/MinIO (AGPL-free permissive image inventory)</text>\n\n  <line x1=\"330\" y1=\"144\" x2=\"330\" y2=\"166\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr10)\"/>\n  <line x1=\"448\" y1=\"242\" x2=\"470\" y2=\"242\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr10)\"/>\n\n  <rect x=\"24\" y=\"336\" width=\"872\" height=\"110\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"360\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">Internal Observability Profile (SSH-Tunnel Only; BrowserToken Auth on Aspire)</text>\n  <text x=\"40\" y=\"382\" font-size=\"11\" fill=\"var(--svg-text)\">• OTel Collector Contrib (0.120.0) &lt;- API OTLP/gRPC (GenAI semconv v1.36.0 + SensitiveDataScrubbingProcessor)</text>\n  <text x=\"40\" y=\"402\" font-size=\"11\" fill=\"var(--svg-muted)\">• Prometheus v3.2.1 (30d TSDB, alert rules) + Alertmanager v0.28.1 + Pushgateway v1.11.0 (JMeter metrics)</text>\n  <text x=\"40\" y=\"422\" font-size=\"11\" fill=\"var(--svg-muted)\">• Aspire Dashboard 9.1 (DASHBOARD__FRONTEND__AUTHMODE=BrowserToken) · Perses dashboards via docker/observability/</text>\n</svg>"
  },
  "svg-11-m12-egress": {
    "title": "M12 External AI Egress Policy, PII Redactor, SSRF Defense and Pre-Egress Audit",
    "caption": "IngestionAiProviderRouter evaluates ExternalAiEgressPolicy, resolves env/file RedactedSecret, runs ExternalEgressPiiRedactor, inserts pre-egress Allowed audit, and calls HemouExternalAi with ConnectCallback SSRF and BoundedResponseReader.",
    "svg": "<svg viewBox=\"0 0 920 470\" role=\"img\" aria-labelledby=\"t11 d11\">\n  <title id=\"t11\">M12 External AI Egress Policy, PII Redactor, SSRF Defense and Pre-Egress Audit</title>\n  <desc id=\"d11\">IngestionAiProviderRouter evaluates ExternalAiEgressPolicy, resolves env/file RedactedSecret, runs ExternalEgressPiiRedactor, inserts pre-egress Allowed audit, and calls HemouExternalAi with ConnectCallback SSRF and BoundedResponseReader.</desc>\n  <defs>\n    <marker id=\"arr11\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\">\n      <path d=\"M0,1 L10,5 L0,9 z\" fill=\"var(--svg-accent)\"/>\n    </marker>\n  </defs>\n  <rect x=\"8\" y=\"8\" width=\"904\" height=\"454\" rx=\"12\" fill=\"var(--svg-bg)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"24\" y=\"34\" font-size=\"15\" font-weight=\"700\" fill=\"var(--svg-text)\">M12 External AI Ingestion Governance: Policy, PII Redaction, SSRF &amp; Pre-Egress Audit</text>\n\n  <g font-size=\"11\" fill=\"var(--svg-text)\">\n    <rect x=\"24\" y=\"54\" width=\"204\" height=\"96\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-accent)\"/>\n    <text x=\"36\" y=\"76\" font-weight=\"700\" fill=\"var(--svg-accent)\">1. ExternalAiEgressPolicy</text>\n    <text x=\"36\" y=\"96\" fill=\"var(--svg-muted)\">allow_external_ai_egress=true</text>\n    <text x=\"36\" y=\"112\" fill=\"var(--svg-muted)\">AND Public | Internal</text>\n    <text x=\"36\" y=\"128\" fill=\"var(--svg-warn)\">Denied -&gt; FallbackLocal (if</text>\n    <text x=\"36\" y=\"142\" fill=\"var(--svg-warn)\">dims match) or Fail Closed</text>\n\n    <rect x=\"252\" y=\"54\" width=\"208\" height=\"96\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-border)\"/>\n    <text x=\"264\" y=\"76\" font-weight=\"700\">2. ExternalEgressPiiRedactor</text>\n    <text x=\"264\" y=\"96\" fill=\"var(--svg-muted)\">Always-on: emails, phones, SSN,</text>\n    <text x=\"264\" y=\"112\" fill=\"var(--svg-muted)\">Luhn cards, JWT/sk- keys, IPs</text>\n    <text x=\"264\" y=\"128\" fill=\"var(--svg-muted)\">Raw OCR images refused when</text>\n    <text x=\"264\" y=\"142\" fill=\"var(--svg-muted)\">pii_redaction_before_external</text>\n\n    <rect x=\"484\" y=\"54\" width=\"194\" height=\"96\" rx=\"8\" fill=\"var(--svg-accent-soft)\" stroke=\"var(--svg-accent)\"/>\n    <text x=\"496\" y=\"76\" font-weight=\"700\" fill=\"var(--svg-accent)\">3. Pre-Egress Durable Audit</text>\n    <text x=\"496\" y=\"96\" fill=\"var(--svg-text)\">PersistImmediateAsync inserts</text>\n    <text x=\"496\" y=\"112\" fill=\"var(--svg-text)\">Allowed BEFORE HTTP send</text>\n    <text x=\"496\" y=\"128\" fill=\"var(--svg-muted)\">Insert fails -&gt; abort call!</text>\n    <text x=\"496\" y=\"142\" fill=\"var(--svg-muted)\">Secret: env:/file: RedactedSecret</text>\n\n    <rect x=\"702\" y=\"54\" width=\"194\" height=\"96\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-ok)\"/>\n    <text x=\"714\" y=\"76\" font-weight=\"700\" fill=\"var(--svg-ok)\">4. External AI Endpoint</text>\n    <text x=\"714\" y=\"96\" fill=\"var(--svg-muted)\">Embedding / Extraction / OCR</text>\n    <text x=\"714\" y=\"112\" fill=\"var(--svg-muted)\">Per-provider Polly v8</text>\n    <text x=\"714\" y=\"128\" fill=\"var(--svg-muted)\">(RPM, TPD, breaker, retry)</text>\n    <text x=\"714\" y=\"142\" fill=\"var(--svg-muted)\">Chat/RAG stays unchanged</text>\n  </g>\n  <line x1=\"228\" y1=\"102\" x2=\"250\" y2=\"102\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr11)\"/>\n  <line x1=\"460\" y1=\"102\" x2=\"482\" y2=\"102\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr11)\"/>\n  <line x1=\"678\" y1=\"102\" x2=\"700\" y2=\"102\" stroke=\"var(--svg-accent)\" stroke-width=\"2\" marker-end=\"url(#arr11)\"/>\n\n  <rect x=\"24\" y=\"172\" width=\"872\" height=\"156\" rx=\"8\" fill=\"var(--svg-surface-alt)\" stroke=\"var(--svg-border)\"/>\n  <text x=\"40\" y=\"196\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-text)\">SSRF, DNS Rebinding &amp; Response-Size Hardening (Named HttpClient \"HemouExternalAi\")</text>\n  <text x=\"40\" y=\"220\" font-size=\"11\" fill=\"var(--svg-text)\">• ExternalEndpointValidator: HTTPS outside Development, no userinfo/fragments, optional AllowedHosts, blocks loopback/RFC1918/169.254/CGNAT/IPv6.</text>\n  <text x=\"40\" y=\"242\" font-size=\"11\" fill=\"var(--svg-text)\">• SocketsHttpHandler.ConnectCallback: re-validates every resolved IP at TCP connect time (blocks DNS rebinding); AllowAutoRedirect=false.</text>\n  <text x=\"40\" y=\"264\" font-size=\"11\" fill=\"var(--svg-text)\">• BoundedResponseReader / BoundedReadStream / BoundedHttpContent: caps actual bytes read (errors &lt;= min(64 KiB, MaxResponseBytes)).</text>\n  <text x=\"40\" y=\"286\" font-size=\"11\" fill=\"var(--svg-muted)\">• SanitizingOllamaClient + ExternalAiGuardHandler scrub raw upstream bodies and resolved secrets from exceptions &amp; connection probe errors.</text>\n  <text x=\"40\" y=\"308\" font-size=\"11\" fill=\"var(--svg-muted)\">• Migration 0021 clears legacy non-env:/non-file: secret_ref rows to NULL and adds provider capability FKs on admin_index_profiles.</text>\n\n  <rect x=\"24\" y=\"348\" width=\"872\" height=\"100\" rx=\"8\" fill=\"var(--svg-surface)\" stroke=\"var(--svg-accent)\"/>\n  <text x=\"40\" y=\"372\" font-size=\"12\" font-weight=\"700\" fill=\"var(--svg-accent)\">Post-Call Outcome Audit (ExternalAiIngestionAuditedV1)</text>\n  <text x=\"40\" y=\"394\" font-size=\"11\" fill=\"var(--svg-text)\">• Emits Succeeded / Failed with provider ID/kind, model, stage, source, document ID, token counts, and latency.</text>\n  <text x=\"40\" y=\"414\" font-size=\"11\" fill=\"var(--svg-muted)\">• Zero prompts, document bodies, API keys, or query strings ever enter logs, traces, ProblemDetails, or outbox audit payloads.</text>\n  <text x=\"40\" y=\"434\" font-size=\"11\" fill=\"var(--svg-muted)\">• Embedding dimension mismatches fail at binding time (admin.embedding_dimension_mismatch) and runtime (EmbeddingDimensionMismatchException).</text>\n</svg>"
  }
};

window.HEMOU_COURSE.architectureMap = {
  "tableSummary": {
    "createTables": 42,
    "journalTables": 1,
    "totalTables": 43,
    "schemas": 9,
    "extensions": [
      "vector",
      "btree_gist",
      "pg_trgm"
    ],
    "hnswIndexes": 3
  },
  "contexts": [
    {
      "id": "shared-kernel",
      "name": "Shared Kernel",
      "kind": "Foundation",
      "schema": "(none — BCL only)",
      "milestones": [
        "M1",
        "M4",
        "M5",
        "M11"
      ],
      "aggregates": [
        "AggregateRoot",
        "Entity",
        "IDomainEvent",
        "IHasDomainEvents",
        "Result",
        "DomainError",
        "Principal",
        "AccessControlList",
        "PayloadHasher",
        "DataSubjectPrincipals"
      ],
      "contracts": [
        "Zero external dependencies; consumed by Domain, Application, Infrastructure, Api."
      ],
      "isolationRules": [
        "Strictly .NET BCL only; no EF Core, Npgsql, Mediator, or vendor SDK references."
      ],
      "codePaths": [
        "src/Hemou.SharedKernel/AggregateRoot.cs",
        "src/Hemou.SharedKernel/AccessControlList.cs",
        "src/Hemou.SharedKernel/Principal.cs",
        "src/Hemou.SharedKernel/PayloadHasher.cs",
        "src/Hemou.SharedKernel/DataSubjectPrincipals.cs"
      ]
    },
    {
      "id": "knowledge",
      "name": "Knowledge",
      "kind": "Core Context",
      "schema": "knowledge",
      "milestones": [
        "M1",
        "M2",
        "M4",
        "M7",
        "M11"
      ],
      "aggregates": [
        "StoredBlob",
        "Document (child: ExtractedField)",
        "IngestionJob",
        "RevisionGroup",
        "ReviewItem"
      ],
      "contracts": [
        "Invokes IRetrievalProjectionWriter (Decision X1) inside same UoW",
        "Consumes IIndexProfileProvider & IRetrievalChunkReader",
        "Emits DocumentReadyForIndexing, DocumentAclChanged, DocumentRemovedFromIndex, MetadataCorrectionApplied"
      ],
      "isolationRules": [
        "Deny-by-default non-empty ACL",
        "Extracted metadata can never mutate ACL",
        "Human-corrected fields immune to overwrite",
        "Zero direct SQL references to retrieval.* tables"
      ],
      "codePaths": [
        "src/Hemou.Domain/Knowledge/",
        "src/Hemou.Application/Knowledge/",
        "src/Hemou.Infrastructure/Knowledge/",
        "src/Hemou.ParseWorker/"
      ]
    },
    {
      "id": "retrieval",
      "name": "Retrieval",
      "kind": "Core Context (CQRS Index/Query)",
      "schema": "retrieval",
      "milestones": [
        "M1",
        "M3",
        "M8",
        "M9",
        "M10"
      ],
      "aggregates": [
        "ChunkProjection (projection)",
        "DocumentMetadataProjection (projection)",
        "CodeRepositoryAcl (projection)",
        "ApiContractAcl (tombstone projection)",
        "IndexProfile",
        "QueryRoutingPlan",
        "RoutingReason"
      ],
      "contracts": [
        "Exposes IRetrievalProjectionWriter (Decision X1)",
        "Exposes IHybridSearchReadStore, IMetadataQueryReadStore, IReranker, IQueryRouter",
        "Reads SoftwareKnowledge live via IServiceGraphReadService (M10)"
      ],
      "isolationRules": [
        "Every SQL query pre-filters allowed_principals && @principals before ranking",
        "Never joins knowledge.* or software_knowledge.* tables",
        "Rank-only cross-profile RRF (k=60); AbstentionPolicy never uses RRF score"
      ],
      "codePaths": [
        "src/Hemou.Domain/Retrieval/",
        "src/Hemou.Application/Retrieval/",
        "src/Hemou.Infrastructure/Retrieval/"
      ]
    },
    {
      "id": "conversation",
      "name": "Conversation",
      "kind": "Core Context",
      "schema": "conversation",
      "milestones": [
        "M0",
        "M3",
        "M4",
        "M6",
        "M9",
        "M10",
        "M11"
      ],
      "aggregates": [
        "Conversation (children: Message, MessageFeedback; VO: Citation)"
      ],
      "contracts": [
        "Queries Retrieval contracts & invokes Workflow read/workflow commands",
        "Emits ChatTurnCompleted (Audit) and FeedbackSubmitted (Evaluation)"
      ],
      "isolationRules": [
        "Owner-principal-only read/rename/append/delete",
        "Citations grounded in verified chunk/edge IDs",
        "CompositeCitationAclVerifier re-checks live ACLs on every history read and follow-up"
      ],
      "codePaths": [
        "src/Hemou.Domain/Conversation/Conversation.cs",
        "src/Hemou.Application/Conversation/",
        "src/Hemou.Infrastructure/Conversation/"
      ]
    },
    {
      "id": "workflow",
      "name": "Workflow",
      "kind": "Core Context",
      "schema": "workflow",
      "milestones": [
        "M4",
        "M5",
        "M6",
        "M11"
      ],
      "aggregates": [
        "WorkflowRun (child: WorkflowStep)",
        "ApprovalRequest (VO: ActionDiff, IdempotencyKey)"
      ],
      "contracts": [
        "Consumes ICurrentUserAccessor, IUserTokenAccessor, IDocumentAclChecker, IWorkflowToolCatalog",
        "Emits ToolInvocationAudited, ApprovalDecisionAudited, ApprovalStatusChanged"
      ],
      "isolationRules": [
        "Zero bearer/refresh tokens persisted in serialized_agent_state",
        "Exactly-once execution via uq_approval_requests_idempotency_key + CAS TryClaimAsync",
        "Separation of duties; startup recovery moves DispatchPending -> AwaitingReauthorization"
      ],
      "codePaths": [
        "src/Hemou.Domain/Workflow/",
        "src/Hemou.Application/Workflow/",
        "src/Hemou.Infrastructure/Workflow/"
      ]
    },
    {
      "id": "identity",
      "name": "Identity & Access",
      "kind": "Supporting & Governance",
      "schema": "identity (0020)",
      "milestones": [
        "M4",
        "M11"
      ],
      "aggregates": [
        "DataSubjectRequest (M11)",
        "AuthenticatedUser",
        "HemouRole",
        "AclOverrideRule",
        "AccessReviewSnapshot"
      ],
      "contracts": [
        "Exposes ICurrentUserAccessor, IUserTokenAccessor, CallerIdentityDto",
        "Emits UserDataDeletionRequestedV1 via M6 outbox"
      ],
      "isolationRules": [
        "No local user-password store (Keycloak OIDC IdP)",
        "Self-only DSR or audited Admin",
        "Admin does not bypass document ACLs on content reads (404)"
      ],
      "codePaths": [
        "src/Hemou.Domain/Identity/",
        "src/Hemou.Application/Identity/",
        "src/Hemou.Infrastructure/Identity/"
      ]
    },
    {
      "id": "audit",
      "name": "Audit",
      "kind": "Supporting & Governance",
      "schema": "audit (+ hemou_meta.outbox_*)",
      "milestones": [
        "M6",
        "M11",
        "M12"
      ],
      "aggregates": [
        "AuditEntry (append-only hash chain)",
        "AuditPayload (retention-managed)",
        "AuditChainVerifier"
      ],
      "contracts": [
        "Consumes outbox events via AuditOutboxConsumer & AuditDsrDeletionOutboxConsumer",
        "Exposes VerifyAuditChainQuery, SearchAuditEntriesQuery, ExportAuditLogQuery (Admin-only)"
      ],
      "isolationRules": [
        "PostgreSQL triggers block UPDATE/DELETE/TRUNCATE on audit.audit_entries",
        "Contiguous sequence_number = head + 1 under pg_advisory_xact_lock",
        "DSR deletion deletes audit_payloads and appends AuditPayloadTombstoned"
      ],
      "codePaths": [
        "src/Hemou.Domain/Audit/",
        "src/Hemou.Application/Audit/",
        "src/Hemou.Infrastructure/Audit/",
        "src/Hemou.Infrastructure/Outbox/"
      ]
    },
    {
      "id": "evaluation",
      "name": "Evaluation",
      "kind": "Supporting & Governance",
      "schema": "evaluation",
      "milestones": [
        "M6",
        "M10",
        "M11"
      ],
      "aggregates": [
        "EvalRun (child: EvalResult)"
      ],
      "contracts": [
        "Evaluates Retrieval & Conversation outputs against eval/golden-dataset.json (PRD §1.5 thresholds)"
      ],
      "isolationRules": [
        "Unmeasured metrics never reported as Passed",
        "Admin-only evaluation endpoints",
        "Deterministic CI eval-smoke gate using frozen embeddings"
      ],
      "codePaths": [
        "src/Hemou.Domain/Evaluation/",
        "src/Hemou.Application/Evaluation/",
        "src/Hemou.Infrastructure/Evaluation/"
      ]
    },
    {
      "id": "software-knowledge",
      "name": "Software Knowledge (Track B)",
      "kind": "Track B Context",
      "schema": "software_knowledge",
      "milestones": [
        "M8",
        "M9",
        "M10"
      ],
      "aggregates": [
        "Repository",
        "CodeUnit",
        "ApiContract",
        "RepositoryGraphSlice (service_nodes, node_assertions, graph_edges, graph_slices)"
      ],
      "contracts": [
        "Emits CodeUnitIndexedV1, CodeUnitRemovedV1, RepositoryAclChangedV1, ApiContractIndexedV1, ApiContractRemovedV1, ApiContractAclChangedV1",
        "Exposes IServiceGraphReadService (M10)"
      ],
      "isolationRules": [
        "Never writes directly to retrieval.* or knowledge.*",
        "Zero Git credentials exposed; ImmutableSnapshotRefResolver blocks traversal/symlinks",
        "Per-hop ACL + monotonic acl_version + durable tombstones"
      ],
      "codePaths": [
        "src/Hemou.Domain/SoftwareKnowledge/",
        "src/Hemou.Application/SoftwareKnowledge/",
        "src/Hemou.Infrastructure/SoftwareKnowledge/"
      ]
    },
    {
      "id": "m12-governance",
      "name": "External AI Ingestion Governance (§5.9)",
      "kind": "Governance Overlay (M12)",
      "schema": "hemou_meta (0021 extensions)",
      "milestones": [
        "M12"
      ],
      "aggregates": [
        "DataClassification",
        "ExternalAiEgressPolicy",
        "RedactedSecret",
        "ExternalEgressPiiRedactor",
        "ExternalEndpointValidator"
      ],
      "contracts": [
        "Routes IngestionAiStage (Embedding, Extraction, Ocr) via IngestionAiProviderRouter",
        "Emits ExternalAiIngestionAuditedV1 (pre-egress Allowed + outcome)"
      ],
      "isolationRules": [
        "External egress allowed ONLY when allow_external_ai_egress=true AND Public|Internal",
        "env:/file: secret_ref only; zero plaintext keys",
        "HemouExternalAi ConnectCallback SSRF guard + BoundedResponseReader"
      ],
      "codePaths": [
        "src/Hemou.Application/Security/ExternalAiEgressPolicy.cs",
        "src/Hemou.Infrastructure/Security/",
        "src/Hemou.Infrastructure/Ai/"
      ]
    }
  ],
  "migrations": [
    {
      "id": "0001",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0001_initial_schema.sql",
      "milestone": "M1",
      "schema": "knowledge, retrieval",
      "summary": "Enables pgvector (vector); creates knowledge.{blobs, documents, ingestion_jobs} and retrieval.chunks (unfixed vector, generated tsv, GIN indexes, partial unique active-source job index).",
      "tablesAdded": [
        "knowledge.blobs",
        "knowledge.documents",
        "knowledge.ingestion_jobs",
        "retrieval.chunks"
      ],
      "keyConstraints": [
        "UNIQUE(source, external_id)",
        "GENERATED ALWAYS tsvector",
        "ux_knowledge_ingestion_jobs_active_source"
      ]
    },
    {
      "id": "0002",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0002_job_lease_token.sql",
      "milestone": "M1",
      "schema": "knowledge",
      "summary": "Adds lease_token uuid fencing column to knowledge.ingestion_jobs for stale-worker split-brain protection.",
      "tablesAdded": [],
      "keyConstraints": [
        "Fenced SQL predicates on lease_token"
      ]
    },
    {
      "id": "0003",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0003_document_intelligence_schema.sql",
      "milestone": "M2",
      "schema": "knowledge, retrieval",
      "summary": "Creates revision_groups, extracted_fields, and review_items; adds classification/revision columns and indexes on documents and chunks.",
      "tablesAdded": [
        "knowledge.revision_groups",
        "knowledge.extracted_fields",
        "knowledge.review_items"
      ],
      "keyConstraints": [
        "DEFERRABLE current_document_id FK",
        "UNIQUE(document_id, field_name)"
      ]
    },
    {
      "id": "0004",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0004_revision_and_review_unique_indexes.sql",
      "milestone": "M2",
      "schema": "knowledge",
      "summary": "Adds partial unique pending review dedup index and temporary current-revision unique index.",
      "tablesAdded": [],
      "keyConstraints": [
        "ux_knowledge_review_items_pending_dedup"
      ]
    },
    {
      "id": "0005",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0005_deferrable_current_revision_constraint.sql",
      "milestone": "M2",
      "schema": "knowledge",
      "summary": "Enables btree_gist; replaces temporary unique index with deferrable GiST exclusion constraint ex_documents_single_current; makes extracted_fields geometry nullable.",
      "tablesAdded": [],
      "keyConstraints": [
        "ex_documents_single_current (DEFERRABLE INITIALLY DEFERRED)"
      ]
    },
    {
      "id": "0006",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0006_hybrid_retrieval_and_conversations.sql",
      "milestone": "M3",
      "schema": "retrieval, conversation",
      "summary": "Adds partial HNSW index ix_retrieval_chunks_docs_hnsw (1024d), retrieval.document_metadata + backfill, and conversation.{conversations, messages, message_citations}.",
      "tablesAdded": [
        "retrieval.document_metadata",
        "conversation.conversations",
        "conversation.messages",
        "conversation.message_citations"
      ],
      "keyConstraints": [
        "ix_retrieval_chunks_docs_hnsw (vector(1024))",
        "Zero cross-schema FKs"
      ]
    },
    {
      "id": "0007",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0007_upload_jobs_and_creator.sql",
      "milestone": "M4",
      "schema": "knowledge",
      "summary": "Adds created_by & target_document_id to ingestion_jobs; redefines ux_knowledge_ingestion_jobs_active_source excluding SingleDocument.",
      "tablesAdded": [],
      "keyConstraints": [
        "Concurrent SingleDocument uploads allowed"
      ]
    },
    {
      "id": "0008",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0008_document_acl_overrides.sql",
      "milestone": "M4",
      "schema": "knowledge",
      "summary": "Adds acl_overridden, acl_overridden_by, and acl_overridden_at to knowledge.documents.",
      "tablesAdded": [],
      "keyConstraints": [
        "Preserves AclOverrideRule across re-ingestion"
      ]
    },
    {
      "id": "0009",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0009_workflows_and_approvals.sql",
      "milestone": "M5",
      "schema": "workflow",
      "summary": "Creates workflow.{workflow_runs, workflow_steps, approval_requests} with AF JSONB checkpoint, ActionDiff columns, idempotency_key, and dispatch_attempted_at.",
      "tablesAdded": [
        "workflow.workflow_runs",
        "workflow.workflow_steps",
        "workflow.approval_requests"
      ],
      "keyConstraints": [
        "uq_approval_requests_idempotency_key",
        "row_version CAS"
      ]
    },
    {
      "id": "0010",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0010_outbox_and_audit.sql",
      "milestone": "M6",
      "schema": "hemou_meta, audit",
      "summary": "Creates hemou_meta.{outbox_messages, outbox_consumer_dedupe} and append-only audit.{audit_entries, audit_payloads} with genesis row 0 and mutation/truncate triggers.",
      "tablesAdded": [
        "hemou_meta.outbox_messages",
        "hemou_meta.outbox_consumer_dedupe",
        "audit.audit_entries",
        "audit.audit_payloads"
      ],
      "keyConstraints": [
        "trg_audit_entries_no_update_delete",
        "trg_audit_entries_no_truncate"
      ]
    },
    {
      "id": "0011",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0011_feedback_and_evaluation.sql",
      "milestone": "M6",
      "schema": "conversation, evaluation",
      "summary": "Adds conversation.message_feedback and evaluation.{eval_runs, eval_results}.",
      "tablesAdded": [
        "conversation.message_feedback",
        "evaluation.eval_runs",
        "evaluation.eval_results"
      ],
      "keyConstraints": [
        "UNIQUE(message_id, user_principal)",
        "UNIQUE(eval_run_id, question_id)"
      ]
    },
    {
      "id": "0012",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0012_admin_configuration.sql",
      "milestone": "M7",
      "schema": "hemou_meta",
      "summary": "Creates 7 runtime admin configuration override tables: admin_{sources, formats, document_types, templates, index_profiles, ai_providers, settings}.",
      "tablesAdded": [
        "hemou_meta.admin_sources",
        "hemou_meta.admin_formats",
        "hemou_meta.admin_document_types",
        "hemou_meta.admin_templates",
        "hemou_meta.admin_index_profiles",
        "hemou_meta.admin_ai_providers",
        "hemou_meta.admin_settings"
      ],
      "keyConstraints": [
        "CHECK (id = 1) singleton admin_settings",
        "CHECK embedding_dimensions 64..4096"
      ]
    },
    {
      "id": "0013",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0013_archive_lineage_and_dead_letter.sql",
      "milestone": "M7",
      "schema": "knowledge",
      "summary": "Adds self-referencing parent_document_id to knowledge.documents and retry_count + DeadLettered status constraint to knowledge.ingestion_jobs.",
      "tablesAdded": [],
      "keyConstraints": [
        "ck_knowledge_ingestion_jobs_status",
        "parent_document_id SET NULL"
      ]
    },
    {
      "id": "0014",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0014_software_knowledge_schema.sql",
      "milestone": "M8",
      "schema": "software_knowledge",
      "summary": "Enables pg_trgm; creates code_repositories, code_snapshots, code_units, and code_symbols (with gin_trgm_ops FQN index).",
      "tablesAdded": [
        "software_knowledge.code_repositories",
        "software_knowledge.code_snapshots",
        "software_knowledge.code_units",
        "software_knowledge.code_symbols"
      ],
      "keyConstraints": [
        "Composite PK(repository_id, commit_sha, relative_path)",
        "ix_code_symbols_fqn_trgm"
      ]
    },
    {
      "id": "0015",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0015_retrieval_source_identity_and_code_profile.sql",
      "milestone": "M8",
      "schema": "retrieval",
      "summary": "Adds source_context, source_entity_id, code_locator, nullable document_id, code HNSW index (768d), and retrieval.code_repository_acls.",
      "tablesAdded": [
        "retrieval.code_repository_acls"
      ],
      "keyConstraints": [
        "ix_retrieval_chunks_code_hnsw (vector(768))",
        "chk_retrieval_chunks_knowledge_document_id"
      ]
    },
    {
      "id": "0016",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0016_api_contracts_schema.sql",
      "milestone": "M9",
      "schema": "software_knowledge",
      "summary": "Creates api_contracts and api_operations with effective_auth_requirements_json defaulting to Unknown.",
      "tablesAdded": [
        "software_knowledge.api_contracts",
        "software_knowledge.api_operations"
      ],
      "keyConstraints": [
        "uq_api_contracts_repository_path UNIQUE NULLS NOT DISTINCT",
        "uq_api_operations_contract_identifier"
      ]
    },
    {
      "id": "0017",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0017_retrieval_api_specs_profile.sql",
      "milestone": "M9",
      "schema": "retrieval",
      "summary": "Adds api_locator JSONB and api_specs HNSW index (768d) to retrieval.chunks; creates retrieval.api_contract_acls tombstone guard table.",
      "tablesAdded": [
        "retrieval.api_contract_acls"
      ],
      "keyConstraints": [
        "ix_retrieval_chunks_api_specs_hnsw (vector(768))",
        "is_deleted durable tombstone"
      ]
    },
    {
      "id": "0018",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0018_service_graph_schema.sql",
      "milestone": "M10",
      "schema": "software_knowledge",
      "summary": "Creates service_nodes, node_assertions, and graph_edges with no-self-loop, line-range, and provenance checks.",
      "tablesAdded": [
        "software_knowledge.service_nodes",
        "software_knowledge.node_assertions",
        "software_knowledge.graph_edges"
      ],
      "keyConstraints": [
        "ck_graph_edges_no_self_loop",
        "uq_service_nodes_canonical_key"
      ]
    },
    {
      "id": "0019",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0019_service_graph_traversal_and_slices.sql",
      "milestone": "M10",
      "schema": "software_knowledge",
      "summary": "Adds 6 graph traversal/lower indexes and software_knowledge.graph_slices monotonic acl_version + tombstone table (no FK to code_repositories).",
      "tablesAdded": [
        "software_knowledge.graph_slices"
      ],
      "keyConstraints": [
        "No FK to code_repositories so tombstones survive delete"
      ]
    },
    {
      "id": "0020",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0020_data_subject_requests.sql",
      "milestone": "M11",
      "schema": "identity",
      "summary": "Creates identity schema and identity.data_subject_requests table tracking DSR Export/Delete steps and status.",
      "tablesAdded": [
        "identity.data_subject_requests"
      ],
      "keyConstraints": [
        "CHECK request_type IN ('Export','Delete')",
        "completed_steps text[]"
      ]
    },
    {
      "id": "0021",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0021_external_ai_ingestion_providers.sql",
      "milestone": "M12",
      "schema": "hemou_meta",
      "summary": "Extends admin_ai_providers (capabilities, auth_scheme, is_external, RPM/TPD, secret_ref regex check & legacy NULL clear), admin_sources (classification & egress flags), and admin_index_profiles (per-stage provider FKs).",
      "tablesAdded": [],
      "keyConstraints": [
        "ck_admin_ai_providers_secret_ref_format",
        "ck_admin_sources_data_classification",
        "ON DELETE RESTRICT provider FKs"
      ]
    },
    {
      "id": "0022",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0022_workflow_approval_status_updated_at_and_cache_state.sql",
      "milestone": "O1 A1 (v1.1.0)",
      "schema": "workflow, hemou_meta",
      "summary": "Adds workflow.approval_requests.status_updated_at and creates hemou_meta.retrieval_cache_state singleton row for PostgreSQL LISTEN/NOTIFY cache epoch coordination.",
      "tablesAdded": [
        "hemou_meta.retrieval_cache_state"
      ],
      "keyConstraints": [
        "CHECK (id = 1)"
      ]
    },
    {
      "id": "0023",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0023_workflow_approval_status_updated_at_backfill.sql",
      "milestone": "O1 A1 (v1.1.0)",
      "schema": "workflow",
      "summary": "Backfills approval_requests.status_updated_at from executed_at, decided_at, execution_intent_recorded_at, or created_at.",
      "tablesAdded": [],
      "keyConstraints": []
    },
    {
      "id": "0024",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0024_workflow_recovery_indexes.nontransactional.sql",
      "milestone": "O1 A1 (v1.1.0)",
      "schema": "workflow",
      "summary": "Creates concurrent partial/composite workflow recovery indexes (ix_workflow_runs_active_updated_at, ix_approval_requests_status_updated_at) outside a transaction.",
      "tablesAdded": [],
      "keyConstraints": [
        "CREATE INDEX CONCURRENTLY (non-transactional)"
      ]
    },
    {
      "id": "0025",
      "file": "src/Hemou.Infrastructure/Persistence/Migrations/0025_admin_document_types_legacy_validator_key.sql",
      "milestone": "v1.1.0",
      "schema": "hemou_meta",
      "summary": "Migrates legacy admin_document_types.fields JSON entries storing built-in validator keys in validationRegex to validatorKey.",
      "tablesAdded": [],
      "keyConstraints": []
    }
  ]
};

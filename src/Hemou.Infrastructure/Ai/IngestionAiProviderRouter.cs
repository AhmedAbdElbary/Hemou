using System.Diagnostics;
using Hemou.Application.Admin;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Knowledge.Ocr;
using Hemou.Application.Security;
using Hemou.Infrastructure.Knowledge.Ocr;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Resilience;
using Hemou.Infrastructure.Security;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OllamaSharp;
using Polly;

namespace Hemou.Infrastructure.Ai;

public sealed class IngestionAiProviderRouter(
    IAdminConfigurationSnapshotProvider? snapshotProvider,
    ExternalAiEgressPolicy egressPolicy,
    IExternalEndpointValidator endpointValidator,
    ISecretResolver secretResolver,
    IHttpClientFactory httpClientFactory,
    IOptions<AiProviderOptions> globalAiOptions,
    IOptions<OcrOptions> ocrOptions,
    IEmbeddingGenerator<string, Embedding<float>> globalEmbeddingGenerator,
    IChatClient? globalChatClient = null,
    IOcrService? globalOcrService = null,
    HemouResiliencePipelines? resiliencePipelines = null,
    ExternalEgressPiiRedactor? egressPiiRedactor = null,
    IServiceScopeFactory? scopeFactory = null,
    ILogger<IngestionAiProviderRouter>? logger = null,
    Action<ExternalAiIngestionAuditedV1>? auditObserver = null,
    IOptions<ExternalAiOptions>? externalAiOptions = null) : IIngestionAiProviderRouter
{
    private const string PiiRedactionRequiresLocalOcr = "pii_redaction_requires_local_ocr";

    private readonly ExternalProviderPipelineCache _pipelineCache = new();
    private readonly ExternalEgressPiiRedactor _egressPiiRedactor = egressPiiRedactor ?? new ExternalEgressPiiRedactor();

    public async ValueTask<IEmbeddingGenerator<string, Embedding<float>>> ResolveEmbeddingGeneratorAsync(
        string? profileName,
        string? sourceName,
        Guid? documentId = null,
        CancellationToken cancellationToken = default)
    {
        if (snapshotProvider is null || string.IsNullOrWhiteSpace(profileName) || string.IsNullOrWhiteSpace(sourceName))
            return await ResolveGlobalEmbeddingGeneratorAsync(null, sourceName, documentId, contextMissing: true, cancellationToken);

        var snapshot = snapshotProvider.Current;
        var profile = FindProfile(snapshot, profileName);
        var providerId = profile?.EmbeddingProviderId;
        if (string.IsNullOrWhiteSpace(providerId))
            return await ResolveGlobalEmbeddingGeneratorAsync(FindSource(snapshot, sourceName), sourceName, documentId, contextMissing: false, cancellationToken);

        var provider = NormalizeEgressProvider(FindActiveProvider(snapshot, providerId, profileName, IngestionAiStage.Embedding));
        var source = FindSource(snapshot, sourceName);
        var globalOpts = globalAiOptions.Value;
        var hasLocalFallback = IsGlobalEmbeddingVerifiedLocal();
        var dimsMatch = profile is not null && globalOpts.EmbeddingDimensions == profile.EmbeddingDimensions;

        var decision = egressPolicy.Evaluate(
            source,
            provider,
            IngestionAiStage.Embedding,
            hasLocalFallback,
            dimsMatch);

        if (decision.Kind == ExternalAiEgressDecisionKind.Deny)
        {
            await EmitAuditAsync(CreateDecisionAudit(provider, IngestionAiStage.Embedding, sourceName, documentId, "Denied", decision.Reason), cancellationToken);
            throw new InvalidOperationException(
                $"External AI egress denied for source '{sourceName}' at stage 'Embedding': {decision.Reason}");
        }

        if (decision.Kind == ExternalAiEgressDecisionKind.FallbackLocal)
        {
            await EmitAuditAsync(CreateDecisionAudit(provider, IngestionAiStage.Embedding, sourceName, documentId, "FallbackLocal", decision.Reason), cancellationToken);
            return globalEmbeddingGenerator;
        }

        ValidateExternalEndpointIfNeeded(provider);
        var pipeline = GetOrCreatePipeline(provider, snapshot);
        var expectedDims = provider.EmbeddingDimensions ?? profile?.EmbeddingDimensions ?? globalOpts.EmbeddingDimensions;

        return new RoutedEmbeddingGenerator(
            () => CreateEmbeddingGenerator(provider, expectedDims),
            provider,
            sourceName,
            documentId,
            pipeline,
            EmitAuditAsync,
            RedactorFor(source, provider));
    }

    public async ValueTask<IChatClient?> ResolveExtractionChatClientAsync(
        string? profileName,
        string? sourceName,
        Guid? documentId = null,
        CancellationToken cancellationToken = default)
    {
        if (snapshotProvider is null || string.IsNullOrWhiteSpace(profileName) || string.IsNullOrWhiteSpace(sourceName))
            return await ResolveGlobalChatClientAsync(null, sourceName, documentId, contextMissing: true, cancellationToken);

        var snapshot = snapshotProvider.Current;
        var profile = FindProfile(snapshot, profileName);
        var providerId = profile?.ExtractionProviderId;
        if (string.IsNullOrWhiteSpace(providerId))
            return await ResolveGlobalChatClientAsync(FindSource(snapshot, sourceName), sourceName, documentId, contextMissing: false, cancellationToken);

        var provider = NormalizeEgressProvider(FindActiveProvider(snapshot, providerId, profileName, IngestionAiStage.Extraction));
        var source = FindSource(snapshot, sourceName);
        var hasLocalFallback = IsGlobalChatVerifiedLocal();

        var decision = egressPolicy.Evaluate(
            source,
            provider,
            IngestionAiStage.Extraction,
            hasLocalFallback);

        if (decision.Kind == ExternalAiEgressDecisionKind.Deny)
        {
            await EmitAuditAsync(CreateDecisionAudit(provider, IngestionAiStage.Extraction, sourceName, documentId, "Denied", decision.Reason), cancellationToken);
            throw new InvalidOperationException(
                $"External AI egress denied for source '{sourceName}' at stage 'Extraction': {decision.Reason}");
        }

        if (decision.Kind == ExternalAiEgressDecisionKind.FallbackLocal)
        {
            await EmitAuditAsync(CreateDecisionAudit(provider, IngestionAiStage.Extraction, sourceName, documentId, "FallbackLocal", decision.Reason), cancellationToken);
            return globalChatClient;
        }

        ValidateExternalEndpointIfNeeded(provider);
        var pipeline = GetOrCreatePipeline(provider, snapshot);
        return new RoutedChatClient(
            () => CreateChatClient(provider),
            provider,
            sourceName,
            documentId,
            pipeline,
            RedactorFor(source, provider),
            EmitAuditAsync);
    }

    public async ValueTask<IOcrService> ResolveOcrServiceAsync(
        string? profileName,
        string? sourceName,
        Guid? documentId = null,
        CancellationToken cancellationToken = default)
    {
        if (snapshotProvider is null || string.IsNullOrWhiteSpace(profileName) || string.IsNullOrWhiteSpace(sourceName))
            return await ResolveGlobalOcrServiceAsync(null, sourceName, documentId, contextMissing: true, cancellationToken);

        var snapshot = snapshotProvider.Current;
        var profile = FindProfile(snapshot, profileName);
        var providerId = profile?.OcrProviderId;
        if (string.IsNullOrWhiteSpace(providerId))
            return await ResolveGlobalOcrServiceAsync(FindSource(snapshot, sourceName), sourceName, documentId, contextMissing: false, cancellationToken);

        var provider = NormalizeEgressProvider(FindActiveProvider(snapshot, providerId, profileName, IngestionAiStage.Ocr));
        var source = FindSource(snapshot, sourceName);
        var hasLocalFallback = IsGlobalOcrVerifiedLocal();

        var decision = egressPolicy.Evaluate(
            source,
            provider,
            IngestionAiStage.Ocr,
            hasLocalFallback);

        if (decision.Kind == ExternalAiEgressDecisionKind.Deny)
        {
            await EmitAuditAsync(CreateDecisionAudit(provider, IngestionAiStage.Ocr, sourceName, documentId, "Denied", decision.Reason), cancellationToken);
            throw new InvalidOperationException(
                $"External AI egress denied for source '{sourceName}' at stage 'Ocr': {decision.Reason}");
        }

        if (decision.Kind == ExternalAiEgressDecisionKind.FallbackLocal)
        {
            await EmitAuditAsync(CreateDecisionAudit(provider, IngestionAiStage.Ocr, sourceName, documentId, "FallbackLocal", decision.Reason), cancellationToken);
            return globalOcrService!;
        }

        if (provider.IsExternal && RequiresPiiRedaction(source))
        {
            // Raw image/PDF bytes cannot be redacted, so PII pre-redaction forbids external OCR egress.
            if (hasLocalFallback)
            {
                await EmitAuditAsync(CreateDecisionAudit(provider, IngestionAiStage.Ocr, sourceName, documentId, "FallbackLocal", PiiRedactionRequiresLocalOcr), cancellationToken);
                return globalOcrService!;
            }

            await EmitAuditAsync(CreateDecisionAudit(provider, IngestionAiStage.Ocr, sourceName, documentId, "Denied", PiiRedactionRequiresLocalOcr), cancellationToken);
            throw new InvalidOperationException(
                $"External AI egress denied for source '{sourceName}' at stage 'Ocr': {PiiRedactionRequiresLocalOcr}");
        }

        ValidateExternalEndpointIfNeeded(provider);
        var pipeline = GetOrCreatePipeline(provider, snapshot);
        var httpClient = CreateHttpClient(provider);
        var innerOcr = new ExternalHttpOcrService(httpClient, provider, secretResolver, ocrOptions);

        return new RoutedOcrService(
            innerOcr,
            provider,
            sourceName,
            documentId,
            pipeline,
            EmitAuditAsync);
    }

    private IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(
        AdminAiProviderDto provider,
        int expectedDimensions)
    {
        var apiKey = ResolveApiKey(provider);
        var httpClient = CreateHttpClient(provider);
        var opts = BuildProviderOptions(provider, apiKey, expectedDimensions);

        return provider.Provider switch
        {
            "Ollama" => CreateOllamaClient(httpClient, provider, apiKey),
            "OpenAI" or "OpenAICompatible" => new OpenAiEmbeddingAdapter(httpClient, opts, provider.AuthScheme, provider.AuthHeaderName),
            "AzureOpenAI" => new AzureOpenAiEmbeddingAdapter(httpClient, opts, provider.AuthScheme, provider.AuthHeaderName),
            _ => throw new InvalidOperationException($"Unsupported embedding provider '{provider.Provider}'.")
        };
    }

    private IChatClient CreateChatClient(AdminAiProviderDto provider)
    {
        var apiKey = ResolveApiKey(provider);
        var httpClient = CreateHttpClient(provider);
        var opts = BuildProviderOptions(provider, apiKey, globalAiOptions.Value.EmbeddingDimensions);

        return provider.Provider switch
        {
            "Ollama" => CreateOllamaClient(httpClient, provider, apiKey),
            "OpenAI" or "OpenAICompatible" => new OpenAiChatAdapter(httpClient, opts, provider.AuthScheme, provider.AuthHeaderName),
            "AzureOpenAI" => new AzureOpenAiChatAdapter(httpClient, opts, provider.AuthScheme, provider.AuthHeaderName),
            _ => throw new InvalidOperationException($"Unsupported extraction chat provider '{provider.Provider}'.")
        };
    }

    private HttpClient CreateHttpClient(AdminAiProviderDto provider) =>
        httpClientFactory.CreateClient(provider.IsExternal ? ExternalAiHttpClientFactory.ClientName : "HemouAi");

    private string? ResolveApiKey(AdminAiProviderDto provider)
    {
        if (string.Equals(provider.AuthScheme, "none", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(provider.SecretRef))
        {
            return null;
        }

        return secretResolver.Resolve(provider.SecretRef).Reveal();
    }

    private void ValidateExternalEndpointIfNeeded(AdminAiProviderDto provider)
    {
        if (!provider.IsExternal)
            return;

        if (!endpointValidator.TryValidate(provider.Endpoint, out _, out var error))
            throw new InvalidOperationException($"External AI provider '{provider.Id}' has invalid endpoint: {error}");
    }

    private ResiliencePipeline GetOrCreatePipeline(AdminAiProviderDto provider, AdminConfigurationSnapshot snapshot)
    {
        if (resiliencePipelines is null)
            return ResiliencePipeline.Empty;

        return _pipelineCache
            .GetOrCreate(snapshot, provider, p => resiliencePipelines.CreateExternalProviderPipeline(p.MaxRequestsPerMinute))
            .Pipeline;
    }

    private AiProviderOptions BuildProviderOptions(
        AdminAiProviderDto provider,
        string? apiKey,
        int embeddingDimensions)
    {
        var global = globalAiOptions.Value;
        return new AiProviderOptions
        {
            Provider = provider.Provider,
            ChatProvider = provider.Provider,
            HostingMode = global.HostingMode,
            Endpoint = provider.Endpoint,
            ApiKey = apiKey,
            DeploymentName = provider.DeploymentName,
            ApiVersion = global.ApiVersion,
            RequestTimeoutSeconds = global.RequestTimeoutSeconds,
            ChatModel = provider.Model,
            EmbeddingModel = provider.Model,
            EmbeddingDimensions = Math.Max(1, embeddingDimensions),
            Temperature = 0f
        };
    }

    // Audit persistence failures are never swallowed: callers fail closed before (or the ingestion step after) egress.
    private async Task EmitAuditAsync(ExternalAiIngestionAuditedV1 evt, CancellationToken cancellationToken)
    {
        auditObserver?.Invoke(evt);
        if (scopeFactory is null)
            return;

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var outbox = scope.ServiceProvider.GetService<ScopedIntegrationEventOutbox>()
                ?? throw new InvalidOperationException("ScopedIntegrationEventOutbox is not registered; external AI audit cannot be persisted.");
            await outbox.PersistImmediateAsync(evt, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogError(ex, "Failed to persist ExternalAiIngestionAuditedV1 for provider {ProviderId}; failing closed.", evt.ProviderId);
            throw new InvalidOperationException("External AI ingestion audit could not be persisted; the AI call was not allowed to proceed or complete.", ex);
        }
    }

    // Unbound stages use the global client. Only a verified local destination (Ollama/TesseractHttp on a
    // loopback or Hemou:ExternalAi:TrustedLocalHosts endpoint) bypasses the source egress policy.
    private async ValueTask<IEmbeddingGenerator<string, Embedding<float>>> ResolveGlobalEmbeddingGeneratorAsync(
        AdminSourceDto? source,
        string? sourceName,
        Guid? documentId,
        bool contextMissing,
        CancellationToken cancellationToken)
    {
        if (IsGlobalEmbeddingVerifiedLocal())
            return globalEmbeddingGenerator;

        var opts = globalAiOptions.Value;
        var provider = CreateGlobalProviderDescriptor(IngestionAiStage.Embedding, opts.Provider, opts.Endpoint, opts.EmbeddingModel);
        await EnsureGlobalEgressAllowedAsync(source, provider, IngestionAiStage.Embedding, sourceName, documentId, contextMissing, cancellationToken);
        await EnsureGlobalEndpointValidAsync(provider, IngestionAiStage.Embedding, sourceName, documentId, cancellationToken);

        return new RoutedEmbeddingGenerator(
            () => CreateGlobalExternalEmbeddingGenerator(provider),
            provider,
            sourceName!,
            documentId,
            ResiliencePipeline.Empty,
            EmitAuditAsync,
            RedactorFor(source, provider));
    }

    private async ValueTask<IChatClient?> ResolveGlobalChatClientAsync(
        AdminSourceDto? source,
        string? sourceName,
        Guid? documentId,
        bool contextMissing,
        CancellationToken cancellationToken)
    {
        if (globalChatClient is null || IsGlobalChatVerifiedLocal())
            return globalChatClient;

        var opts = globalAiOptions.Value;
        var chatProvider = EffectiveGlobalChatProvider();
        var provider = CreateGlobalProviderDescriptor(IngestionAiStage.Extraction, chatProvider, opts.Endpoint, opts.ChatModel);
        await EnsureGlobalEgressAllowedAsync(source, provider, IngestionAiStage.Extraction, sourceName, documentId, contextMissing, cancellationToken);

        // GitHub Copilot chat goes through the Copilot SDK bridge, not an HTTP call to Hemou:Ai:Endpoint.
        Func<IChatClient> chatFactory = () => globalChatClient;
        if (chatProvider is not ("GitHubCopilot" or "CopilotSdk"))
        {
            await EnsureGlobalEndpointValidAsync(provider, IngestionAiStage.Extraction, sourceName, documentId, cancellationToken);
            chatFactory = () => CreateGlobalExternalChatClient(provider);
        }

        return new RoutedChatClient(
            chatFactory,
            provider,
            sourceName!,
            documentId,
            ResiliencePipeline.Empty,
            RedactorFor(source, provider),
            EmitAuditAsync);
    }

    private async ValueTask<IOcrService> ResolveGlobalOcrServiceAsync(
        AdminSourceDto? source,
        string? sourceName,
        Guid? documentId,
        bool contextMissing,
        CancellationToken cancellationToken)
    {
        var ocr = globalOcrService ?? throw new InvalidOperationException("No OCR service is registered.");
        if (!ocr.IsEnabled || IsGlobalOcrVerifiedLocal())
            return ocr;

        var opts = ocrOptions.Value;
        var provider = CreateGlobalProviderDescriptor(IngestionAiStage.Ocr, opts.Provider, opts.Endpoint, opts.Provider);
        await EnsureGlobalEgressAllowedAsync(source, provider, IngestionAiStage.Ocr, sourceName, documentId, contextMissing, cancellationToken);
        if (RequiresPiiRedaction(source))
        {
            await EmitAuditAsync(CreateDecisionAudit(provider, IngestionAiStage.Ocr, sourceName!, documentId, "Denied", PiiRedactionRequiresLocalOcr), cancellationToken);
            throw new InvalidOperationException(
                $"External AI egress denied for source '{sourceName}' at stage 'Ocr': {PiiRedactionRequiresLocalOcr}");
        }

        await EnsureGlobalEndpointValidAsync(provider, IngestionAiStage.Ocr, sourceName, documentId, cancellationToken);
        var externalOcr = new HttpOcrService(
            httpClientFactory.CreateClient(ExternalAiHttpClientFactory.ClientName),
            ocrOptions,
            snapshotProvider);

        return new RoutedOcrService(
            externalOcr,
            provider,
            sourceName!,
            documentId,
            ResiliencePipeline.Empty,
            EmitAuditAsync);
    }

    private async Task EnsureGlobalEgressAllowedAsync(
        AdminSourceDto? source,
        AdminAiProviderDto provider,
        IngestionAiStage stage,
        string? sourceName,
        Guid? documentId,
        bool contextMissing,
        CancellationToken cancellationToken)
    {
        var decision = contextMissing
            ? new ExternalAiEgressDecision(ExternalAiEgressDecisionKind.Deny, "ingestion_context_missing")
            : egressPolicy.Evaluate(source, provider, stage, hasLocalFallback: false);
        if (decision.Kind == ExternalAiEgressDecisionKind.Allow)
            return;

        await EmitAuditAsync(CreateDecisionAudit(provider, stage, sourceName ?? string.Empty, documentId, "Denied", decision.Reason), cancellationToken);
        throw new InvalidOperationException(
            $"External AI egress denied for source '{sourceName}' at stage '{stage}' (global provider is not a verified local endpoint): {decision.Reason}");
    }

    private bool IsGlobalEmbeddingVerifiedLocal()
    {
        var opts = globalAiOptions.Value;
        return string.Equals(opts.Provider, "Ollama", StringComparison.OrdinalIgnoreCase) &&
            TrustedLocalAiEndpoint.IsTrusted(opts.Endpoint, TrustedLocalHosts());
    }

    private bool IsGlobalChatVerifiedLocal() =>
        globalChatClient is not null &&
        string.Equals(EffectiveGlobalChatProvider(), "Ollama", StringComparison.OrdinalIgnoreCase) &&
        TrustedLocalAiEndpoint.IsTrusted(globalAiOptions.Value.Endpoint, TrustedLocalHosts());

    private bool IsGlobalOcrVerifiedLocal()
    {
        var opts = ocrOptions.Value;
        return globalOcrService is not null &&
            globalOcrService.IsEnabled &&
            string.Equals(opts.Provider, "TesseractHttp", StringComparison.OrdinalIgnoreCase) &&
            TrustedLocalAiEndpoint.IsTrusted(opts.Endpoint, TrustedLocalHosts());
    }

    // Mirrors AiServiceRegistration: ChatProvider selects the chat client unless it is "Ollama", in which case Provider does.
    private string EffectiveGlobalChatProvider()
    {
        var opts = globalAiOptions.Value;
        return opts.ChatProvider is "GitHubCopilot" or "CopilotSdk" or "OpenAI" or "AzureOpenAI"
            ? opts.ChatProvider
            : opts.Provider;
    }

    private IEnumerable<string> TrustedLocalHosts() =>
        externalAiOptions?.Value.TrustedLocalHosts ?? new ExternalAiOptions().TrustedLocalHosts;

    private AdminAiProviderDto NormalizeEgressProvider(AdminAiProviderDto provider) =>
        provider.IsExternal || TrustedLocalAiEndpoint.IsVerifiablyLocalProvider(provider.Provider, provider.Endpoint, TrustedLocalHosts())
            ? provider
            : provider with { IsExternal = true };

    private ExternalEgressPiiRedactor? RedactorFor(AdminSourceDto? source, AdminAiProviderDto provider) =>
        provider.IsExternal && RequiresPiiRedaction(source) ? _egressPiiRedactor : null;

    // Permitted global external calls get the same endpoint validation as bound external providers; failures are audited.
    private async Task EnsureGlobalEndpointValidAsync(
        AdminAiProviderDto provider,
        IngestionAiStage stage,
        string? sourceName,
        Guid? documentId,
        CancellationToken cancellationToken)
    {
        if (endpointValidator.TryValidate(provider.Endpoint, out _, out var error))
            return;

        await EmitAuditAsync(CreateDecisionAudit(provider, stage, sourceName ?? string.Empty, documentId, "Denied", "external_endpoint_invalid"), cancellationToken);
        throw new InvalidOperationException($"External AI provider '{provider.Id}' has invalid endpoint: {error}");
    }

    // Global external clients are rebuilt over the SSRF-protected "HemouExternalAi" client; the global API key is reused as-is.
    private IEmbeddingGenerator<string, Embedding<float>> CreateGlobalExternalEmbeddingGenerator(AdminAiProviderDto provider)
    {
        var opts = globalAiOptions.Value;
        var httpClient = httpClientFactory.CreateClient(ExternalAiHttpClientFactory.ClientName);
        return opts.Provider switch
        {
            "Ollama" => CreateOllamaClient(httpClient, provider, opts.ApiKey),
            "OpenAI" => new OpenAiEmbeddingAdapter(httpClient, opts),
            "AzureOpenAI" => new AzureOpenAiEmbeddingAdapter(httpClient, opts),
            _ => throw new InvalidOperationException($"Unsupported AI provider: {opts.Provider}")
        };
    }

    private IChatClient CreateGlobalExternalChatClient(AdminAiProviderDto provider)
    {
        var opts = globalAiOptions.Value;
        var httpClient = httpClientFactory.CreateClient(ExternalAiHttpClientFactory.ClientName);
        return provider.Provider switch
        {
            "Ollama" => CreateOllamaClient(httpClient, provider, opts.ApiKey),
            "OpenAI" => new OpenAiChatAdapter(httpClient, opts),
            "AzureOpenAI" => new AzureOpenAiChatAdapter(httpClient, opts),
            _ => throw new InvalidOperationException($"Unsupported AI provider: {provider.Provider}")
        };
    }

    private static bool RequiresPiiRedaction(AdminSourceDto? source) => source?.PiiRedactionBeforeExternal ?? true;

    private static AdminIndexProfileDto? FindProfile(AdminConfigurationSnapshot snapshot, string profileName) =>
        snapshot.IndexProfiles?.FirstOrDefault(p => string.Equals(p.Name, profileName, StringComparison.OrdinalIgnoreCase));

    private static AdminSourceDto? FindSource(AdminConfigurationSnapshot snapshot, string sourceName) =>
        snapshot.Sources.FirstOrDefault(s => string.Equals(s.Name, sourceName, StringComparison.OrdinalIgnoreCase));

    private static AdminAiProviderDto FindActiveProvider(
        AdminConfigurationSnapshot snapshot,
        string providerId,
        string profileName,
        IngestionAiStage stage)
    {
        var provider = snapshot.AiProviders?.FirstOrDefault(p => string.Equals(p.Id, providerId, StringComparison.Ordinal));
        if (provider is null || !provider.IsActive)
        {
            throw new InvalidOperationException(
                $"Configured AI provider '{providerId}' for profile '{profileName}' stage '{stage}' is missing or inactive.");
        }

        return provider;
    }

    private static ExternalAiIngestionAuditedV1 CreateDecisionAudit(
        AdminAiProviderDto provider,
        IngestionAiStage stage,
        string sourceName,
        Guid? documentId,
        string outcome,
        string? reason) =>
        new(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
            provider.Id,
            provider.Provider,
            provider.Model,
            stage.ToString(),
            sourceName,
            documentId,
            null,
            null,
            0,
            outcome,
            reason);

    private static AdminAiProviderDto CreateGlobalProviderDescriptor(
        IngestionAiStage stage,
        string providerKind,
        string endpoint,
        string model) =>
        new(
            $"global:{stage.ToString().ToLowerInvariant()}",
            stage.ToString(),
            providerKind,
            endpoint,
            model,
            null,
            null,
            false,
            true,
            SupportsEmbeddings: stage == IngestionAiStage.Embedding,
            SupportsExtraction: stage == IngestionAiStage.Extraction,
            SupportsOcr: stage == IngestionAiStage.Ocr,
            IsExternal: true);

    // External Ollama must use the SSRF/DNS-rebinding protected "HemouExternalAi" client, never a private HttpClient.
    private static SanitizingOllamaClient CreateOllamaClient(HttpClient httpClient, AdminAiProviderDto provider, string? credential)
    {
        httpClient.BaseAddress = new Uri(provider.Endpoint);
        return new SanitizingOllamaClient(new OllamaApiClient(httpClient, provider.Model), credential);
    }
}

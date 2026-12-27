using System.Collections.Concurrent;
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
    IPiiRedactor? piiRedactor = null,
    IServiceScopeFactory? scopeFactory = null,
    ILogger<IngestionAiProviderRouter>? logger = null,
    Action<ExternalAiIngestionAuditedV1>? auditObserver = null) : IIngestionAiProviderRouter
{
    private readonly ConcurrentDictionary<(string ProviderId, long Version), ResiliencePipeline> _pipelineCache = new();

    public async ValueTask<IEmbeddingGenerator<string, Embedding<float>>> ResolveEmbeddingGeneratorAsync(
        string? profileName,
        string? sourceName,
        Guid? documentId = null,
        CancellationToken cancellationToken = default)
    {
        if (snapshotProvider is null || string.IsNullOrWhiteSpace(profileName) || string.IsNullOrWhiteSpace(sourceName))
            return globalEmbeddingGenerator;

        var snapshot = snapshotProvider.Current;
        var profile = FindProfile(snapshot, profileName);
        var providerId = profile?.EmbeddingProviderId;
        if (string.IsNullOrWhiteSpace(providerId))
            return globalEmbeddingGenerator;

        var provider = FindActiveProvider(snapshot, providerId, profileName, IngestionAiStage.Embedding);
        var source = FindSource(snapshot, sourceName);
        var globalOpts = globalAiOptions.Value;
        var hasLocalFallback = string.Equals(globalOpts.Provider, "Ollama", StringComparison.OrdinalIgnoreCase);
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
        var pipeline = GetOrCreatePipeline(provider, snapshot.Version);
        var expectedDims = provider.EmbeddingDimensions ?? profile?.EmbeddingDimensions ?? globalOpts.EmbeddingDimensions;

        return new RoutedEmbeddingGenerator(
            () => CreateEmbeddingGenerator(provider, expectedDims),
            provider,
            sourceName,
            documentId,
            pipeline,
            EmitAuditAsync);
    }

    public async ValueTask<IChatClient?> ResolveExtractionChatClientAsync(
        string? profileName,
        string? sourceName,
        Guid? documentId = null,
        CancellationToken cancellationToken = default)
    {
        if (snapshotProvider is null || string.IsNullOrWhiteSpace(profileName) || string.IsNullOrWhiteSpace(sourceName))
            return globalChatClient;

        var snapshot = snapshotProvider.Current;
        var profile = FindProfile(snapshot, profileName);
        var providerId = profile?.ExtractionProviderId;
        if (string.IsNullOrWhiteSpace(providerId))
            return globalChatClient;

        var provider = FindActiveProvider(snapshot, providerId, profileName, IngestionAiStage.Extraction);
        var source = FindSource(snapshot, sourceName);
        var hasLocalFallback = globalChatClient is not null &&
            string.Equals(globalAiOptions.Value.ChatProvider, "Ollama", StringComparison.OrdinalIgnoreCase);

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
        var pipeline = GetOrCreatePipeline(provider, snapshot.Version);
        var redactor = provider.IsExternal && (source?.PiiRedactionBeforeExternal ?? true) ? piiRedactor : null;

        return new RoutedChatClient(
            () => CreateChatClient(provider),
            provider,
            sourceName,
            documentId,
            pipeline,
            redactor,
            EmitAuditAsync);
    }

    public async ValueTask<IOcrService> ResolveOcrServiceAsync(
        string? profileName,
        string? sourceName,
        Guid? documentId = null,
        CancellationToken cancellationToken = default)
    {
        if (snapshotProvider is null || string.IsNullOrWhiteSpace(profileName) || string.IsNullOrWhiteSpace(sourceName))
            return globalOcrService ?? throw new InvalidOperationException("No OCR service is registered.");

        var snapshot = snapshotProvider.Current;
        var profile = FindProfile(snapshot, profileName);
        var providerId = profile?.OcrProviderId;
        if (string.IsNullOrWhiteSpace(providerId))
            return globalOcrService ?? throw new InvalidOperationException("No OCR service is registered.");

        var provider = FindActiveProvider(snapshot, providerId, profileName, IngestionAiStage.Ocr);
        var source = FindSource(snapshot, sourceName);
        var hasLocalFallback = globalOcrService is not null && globalOcrService.IsEnabled;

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

        ValidateExternalEndpointIfNeeded(provider);
        var pipeline = GetOrCreatePipeline(provider, snapshot.Version);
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
            "Ollama" => new OllamaApiClient(new Uri(provider.Endpoint), provider.Model),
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
            "Ollama" => new OllamaApiClient(new Uri(provider.Endpoint), provider.Model),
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

    private ResiliencePipeline GetOrCreatePipeline(AdminAiProviderDto provider, long snapshotVersion)
    {
        if (_pipelineCache.TryGetValue((provider.Id, snapshotVersion), out var cached))
            return cached;

        var pipeline = resiliencePipelines is not null
            ? resiliencePipelines.CreateExternalProviderPipeline(provider.MaxRequestsPerMinute)
            : ResiliencePipeline.Empty;

        _pipelineCache[(provider.Id, snapshotVersion)] = pipeline;
        return pipeline;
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
}

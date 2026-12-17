using Hemou.Application.Admin;
using Hemou.Application.Audit.Contracts;
using Hemou.Infrastructure.Audit;
using Hemou.Application.Knowledge.Ocr;
using Hemou.Application.Security;
using Hemou.Infrastructure.Knowledge.Ocr;
﻿using Hemou.Infrastructure.Resilience;
using Hemou.Infrastructure.Security;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace Hemou.Infrastructure.Ai;

public static class AiServiceRegistration
{
    public static IServiceCollection AddHemouAi(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<AiProviderOptions>()
            .Bind(configuration.GetSection(AiProviderOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => o.Provider is "Ollama" or "AzureOpenAI" or "OpenAI", $"Unsupported {AiProviderOptions.SectionName}:Provider.")
            .Validate(o => o.ChatProvider is "Ollama" or "AzureOpenAI" or "OpenAI" or "GitHubCopilot" or "CopilotSdk", $"Unsupported {AiProviderOptions.SectionName}:ChatProvider.")
            .ValidateOnStart();

        services.AddHttpClient("HemouAi");
        services.AddSingleton<ICopilotSdkChatBridge, NotConfiguredCopilotChatBridge>();
        services.AddScoped<GitHubCopilotChatAdapter>();

        var captureGenAiContent = configuration.GetValue<bool>("Hemou:Observability:CaptureGenAiContent");

        services.AddChatClient(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<AiProviderOptions>>().Value;
            var httpFactory = sp.GetRequiredService<IHttpClientFactory>();
            var client = opts.ChatProvider switch
            {
                "GitHubCopilot" or "CopilotSdk" => sp.GetRequiredService<GitHubCopilotChatAdapter>(),
                "OpenAI" => new OpenAiChatAdapter(
                    httpFactory.CreateClient("HemouAi"),
                    opts,
                    logger: sp.GetService<ILogger<OpenAiChatAdapter>>()),
                "AzureOpenAI" => new AzureOpenAiChatAdapter(
                    httpFactory.CreateClient("HemouAi"),
                    opts,
                    logger: sp.GetService<ILogger<AzureOpenAiChatAdapter>>()),
                _ => CreateChatClient(opts, httpFactory, sp)
            };

            var pipelines = sp.GetService<HemouResiliencePipelines>();
            var resilienceOpts = sp.GetService<IOptions<ResilienceOptions>>();
            return pipelines is not null ? new ResilientChatClient(client, pipelines, resilienceOpts) : client;
        })
        .UseLogging()
        .UseOpenTelemetry(configure: c => c.EnableSensitiveData = captureGenAiContent);

        services.AddEmbeddingGenerator(sp =>
                CreateEmbeddingGenerator(
                    sp.GetRequiredService<IOptions<AiProviderOptions>>().Value,
                    sp.GetRequiredService<IHttpClientFactory>()))
            .UseLogging()
            .UseOpenTelemetry(configure: c => c.EnableSensitiveData = captureGenAiContent);

        services.AddHemouSecrets(configuration);
        services.AddHemouExternalAiSecurity(configuration);

        services.TryAddSingleton(sp => new ExternalEgressPiiRedactor(
            sp.GetService<IOptions<AuditOptions>>()?.Value.PiiPatterns));
        services.TryAddSingleton<IIngestionAiProviderRouter>(sp => new IngestionAiProviderRouter(
            sp.GetService<IAdminConfigurationSnapshotProvider>(),
            sp.GetRequiredService<ExternalAiEgressPolicy>(),
            sp.GetRequiredService<IExternalEndpointValidator>(),
            sp.GetRequiredService<ISecretResolver>(),
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<IOptions<AiProviderOptions>>(),
            sp.GetRequiredService<IOptions<OcrOptions>>(),
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
            sp.GetService<IChatClient>(),
            sp.GetService<IOcrService>(),
            sp.GetService<HemouResiliencePipelines>(),
            sp.GetRequiredService<ExternalEgressPiiRedactor>(),
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetService<ILogger<IngestionAiProviderRouter>>(),
            externalAiOptions: sp.GetService<IOptions<ExternalAiOptions>>()));

        services.TryAddSingleton<IAiProviderConnectionProbe, AiProviderConnectionProbe>();

        return services;
    }

    private static IChatClient CreateChatClient(
        AiProviderOptions o,
        IHttpClientFactory httpFactory,
        IServiceProvider sp) => o.Provider switch
    {
        "Ollama" => new OllamaApiClient(new Uri(o.Endpoint), o.ChatModel),
        "OpenAI" => new OpenAiChatAdapter(
            httpFactory.CreateClient("HemouAi"),
            o,
            logger: sp.GetService<ILogger<OpenAiChatAdapter>>()),
        "AzureOpenAI" => new AzureOpenAiChatAdapter(
            httpFactory.CreateClient("HemouAi"),
            o,
            logger: sp.GetService<ILogger<AzureOpenAiChatAdapter>>()),
        _ => throw new InvalidOperationException($"Unsupported AI provider: {o.Provider}")
    };

    private static IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(
        AiProviderOptions o,
        IHttpClientFactory httpFactory) => o.Provider switch
    {
        "Ollama" => new OllamaApiClient(new Uri(o.Endpoint), o.EmbeddingModel),
        "OpenAI" => new OpenAiEmbeddingAdapter(httpFactory.CreateClient("HemouAi"), o),
        "AzureOpenAI" => new AzureOpenAiEmbeddingAdapter(httpFactory.CreateClient("HemouAi"), o),
        _ => throw new InvalidOperationException($"Unsupported AI provider: {o.Provider}")
    };
}
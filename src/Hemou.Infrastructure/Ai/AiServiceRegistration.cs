using Hemou.Infrastructure.Resilience;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
                "OpenAI" => new OpenAiChatAdapter(httpFactory.CreateClient("HemouAi"), opts),
                "AzureOpenAI" => new AzureOpenAiChatAdapter(httpFactory.CreateClient("HemouAi"), opts),
                _ => CreateChatClient(opts, httpFactory)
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

        return services;
    }

    private static IChatClient CreateChatClient(AiProviderOptions o, IHttpClientFactory httpFactory) => o.Provider switch
    {
        "Ollama" => new OllamaApiClient(new Uri(o.Endpoint), o.ChatModel),
        "OpenAI" => new OpenAiChatAdapter(httpFactory.CreateClient("HemouAi"), o),
        "AzureOpenAI" => new AzureOpenAiChatAdapter(httpFactory.CreateClient("HemouAi"), o),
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
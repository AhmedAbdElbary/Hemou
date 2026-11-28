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
            .Validate(o => o.Provider == "Ollama", $"Unsupported {AiProviderOptions.SectionName}:Provider.")
            .Validate(o => o.ChatProvider is "Ollama" or "GitHubCopilot", $"Unsupported {AiProviderOptions.SectionName}:ChatProvider.")
            .ValidateOnStart();

        services.AddSingleton<ICopilotSdkChatBridge, NotConfiguredCopilotChatBridge>();
        services.AddScoped<GitHubCopilotChatAdapter>();

        var captureGenAiContent = configuration.GetValue<bool>("Hemou:Observability:CaptureGenAiContent");

        services.AddChatClient(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<AiProviderOptions>>().Value;
            return opts.ChatProvider switch
            {
                "GitHubCopilot" => sp.GetRequiredService<GitHubCopilotChatAdapter>(),
                _ => CreateChatClient(opts)
            };
        })
        .UseLogging()
        .UseOpenTelemetry(configure: c => c.EnableSensitiveData = captureGenAiContent);

        services.AddEmbeddingGenerator(sp =>
                CreateEmbeddingGenerator(sp.GetRequiredService<IOptions<AiProviderOptions>>().Value))
            .UseLogging()
            .UseOpenTelemetry(configure: c => c.EnableSensitiveData = captureGenAiContent);

        return services;
    }

    private static IChatClient CreateChatClient(AiProviderOptions o) => o.Provider switch
    {
        "Ollama" => new OllamaApiClient(new Uri(o.Endpoint), o.ChatModel),
        _ => throw new InvalidOperationException($"Unsupported AI provider: {o.Provider}")
    };

    private static IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(AiProviderOptions o) => o.Provider switch
    {
        "Ollama" => new OllamaApiClient(new Uri(o.Endpoint), o.EmbeddingModel),
        _ => throw new InvalidOperationException($"Unsupported AI provider: {o.Provider}")
    };
}
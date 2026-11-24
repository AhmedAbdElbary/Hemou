using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using Hemou.Api.Configuration;
using Hemou.Core.Retrieval;
using Hemou.Infrastructure.Ai;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHemouAi(builder.Configuration);

builder.Services.AddOptions<ChatSettings>()
    .Bind(builder.Configuration.GetSection(ChatSettings.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<CorsSettings>()
    .Bind(builder.Configuration.GetSection(CorsSettings.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>()
    .Configure<IOptions<CorsSettings>>((o, cors) => o.AddDefaultPolicy(p =>
        p.WithOrigins(cors.Value.AllowedOrigins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors();

app.MapGet("/api/health/ai", async (
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    IOptions<AiProviderOptions> aiOptions,
    CancellationToken ct) =>
{
    var ai = aiOptions.Value;
    GeneratedEmbeddings<Embedding<float>> sample;
    try
    {
        sample = await embedder.GenerateAsync(["hemou-health-check"], cancellationToken: ct);
    }
    catch (HttpRequestException)
    {
        return Results.Problem(
            $"AI provider unreachable at {ai.Endpoint}",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var actualDims = sample[0].Vector.Length;

    return actualDims != ai.EmbeddingDimensions
        ? Results.Problem($"Embedding dimension mismatch: configured {ai.EmbeddingDimensions}, model returned {actualDims}.")
        : Results.Ok(new { Service = "Hemou", ai.Provider, ai.ChatModel, ai.EmbeddingModel, Dimensions = actualDims });
});

app.MapPost("/api/chat/stream", (
    ChatRequest request,
    IChatClient chatClient,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<ChatSettings> chatSettings,
    CancellationToken ct) =>
{
    var chat = chatSettings.Value;
    if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > chat.MaxMessageLength)
        return Results.BadRequest($"Message must be between 1 and {chat.MaxMessageLength} characters.");

    return TypedResults.ServerSentEvents(
        StreamTokensAsync(request, chatClient, aiOptions.Value, chat, ct));
});

app.Run();

static async IAsyncEnumerable<SseItem<ChatStreamEvent>> StreamTokensAsync(
    ChatRequest request,
    IChatClient chatClient,
    AiProviderOptions ai,
    ChatSettings chat,
    [EnumeratorCancellation] CancellationToken ct)
{
    List<ChatMessage> messages =
    [
        new(ChatRole.System, chat.SystemPrompt),
        new(ChatRole.User, request.Message)
    ];

    var options = new ChatOptions { Temperature = ai.Temperature };

    await foreach (var update in chatClient.GetStreamingResponseAsync(messages, options, ct))
    {
        if (!string.IsNullOrEmpty(update.Text))
            yield return new SseItem<ChatStreamEvent>(
                new ChatStreamEvent("delta", update.Text, ai.ChatModel), eventType: "delta");
    }

    yield return new SseItem<ChatStreamEvent>(
        new ChatStreamEvent("done", ModelId: ai.ChatModel), eventType: "done");
}
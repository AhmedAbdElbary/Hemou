using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using Hemou.Api.Configuration;
using Hemou.Core.Retrieval;
using Hemou.Infrastructure.Ai;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();

// Return empty 400s (rendered as ProblemDetails by status-code pages) instead of throwing, so Development never shows exception text.
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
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

if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler();

app.UseStatusCodePages();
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
    catch (Exception ex) when (!ct.IsCancellationRequested)
    {
        return AiProviderUnavailable(ex, ai.Endpoint);
    }

    var actualDims = sample[0].Vector.Length;

    return actualDims != ai.EmbeddingDimensions
        ? Results.Problem($"Embedding dimension mismatch: configured {ai.EmbeddingDimensions}, model returned {actualDims}.")
        : Results.Ok(new { Service = "Hemou", ai.Provider, ai.ChatModel, ai.EmbeddingModel, Dimensions = actualDims });
});

app.MapPost("/api/chat/stream", async (
    ChatRequest request,
    IChatClient chatClient,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<ChatSettings> chatSettings,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    var chat = chatSettings.Value;
    if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > chat.MaxMessageLength)
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["message"] = [$"Message must be between 1 and {chat.MaxMessageLength} characters."]
        });

    var ai = aiOptions.Value;
    List<ChatMessage> messages =
    [
        new(ChatRole.System, chat.SystemPrompt),
        new(ChatRole.User, request.Message)
    ];

    var options = new ChatOptions { Temperature = ai.Temperature };
    var updates = chatClient.GetStreamingResponseAsync(messages, options, ct).GetAsyncEnumerator(ct);

    // Pull until the first token so provider failures can still be reported as a 503 before SSE headers are sent.
    string? firstToken = null;
    try
    {
        while (firstToken is null && await updates.MoveNextAsync())
        {
            if (!string.IsNullOrEmpty(updates.Current.Text))
                firstToken = updates.Current.Text;
        }
    }
    catch (Exception) when (ct.IsCancellationRequested)
    {
        await updates.DisposeAsync();
        return Results.Empty;
    }
    catch (Exception ex)
    {
        await updates.DisposeAsync();
        logger.LogError(ex, "AI provider failed before the first token was streamed.");
        return AiProviderUnavailable(ex, ai.Endpoint);
    }

    return TypedResults.ServerSentEvents(
        StreamTokensAsync(updates, firstToken, ai.ChatModel, logger, ct));
});

app.Run();

static async IAsyncEnumerable<SseItem<ChatStreamEvent>> StreamTokensAsync(
    IAsyncEnumerator<ChatResponseUpdate> updates,
    string? firstToken,
    string modelId,
    ILogger logger,
    [EnumeratorCancellation] CancellationToken ct)
{
    try
    {
        if (firstToken is not null)
            yield return new SseItem<ChatStreamEvent>(
                new ChatStreamEvent("delta", firstToken, modelId), eventType: "delta");

        var failed = false;
        while (true)
        {
            string? text;
            try
            {
                if (!await updates.MoveNextAsync())
                    break;

                text = updates.Current.Text;
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                yield break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "AI provider failed after streaming started.");
                failed = true;
                break;
            }

            if (!string.IsNullOrEmpty(text))
                yield return new SseItem<ChatStreamEvent>(
                    new ChatStreamEvent("delta", text, modelId), eventType: "delta");
        }

        yield return failed
            ? new SseItem<ChatStreamEvent>(
                new ChatStreamEvent("error", "The AI provider stopped responding. Please try again.", modelId),
                eventType: "error")
            : new SseItem<ChatStreamEvent>(
                new ChatStreamEvent("done", ModelId: modelId), eventType: "done");
    }
    finally
    {
        await updates.DisposeAsync();
    }
}

static IResult AiProviderUnavailable(Exception ex, string endpoint) =>
    Results.Problem(
        detail: ex switch
        {
            HttpRequestException { StatusCode: null } => $"AI provider unreachable at {endpoint}",
            HttpRequestException { StatusCode: { } status } => $"AI provider at {endpoint} returned {(int)status} ({status})",
            _ => $"AI provider at {endpoint} failed to respond"
        },
        statusCode: StatusCodes.Status503ServiceUnavailable);
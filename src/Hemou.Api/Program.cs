using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using Hemou.Api.Configuration;
using Hemou.Api.Endpoints;
using Hemou.Application;
using Hemou.Application.Common;
using Hemou.Application.Conversation;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Health;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Knowledge.Classification;
using Hemou.Infrastructure.Knowledge.Extraction;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Knowledge.Intelligence;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Queries;
using Hemou.Infrastructure.Knowledge.Revisions;
using Hemou.Infrastructure.Knowledge.Storage;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Mediator;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();

// Return empty 400s (rendered as ProblemDetails by status-code pages) instead of throwing, so Development never shows exception text.
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
builder.Services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
builder.Services.AddHemouApplication();
builder.Services.AddHemouAi(builder.Configuration);
builder.Services.AddHemouPersistence(builder.Configuration);
builder.Services.AddHemouKnowledgeStorage(builder.Configuration);
builder.Services.AddHemouKnowledgeFormats(builder.Configuration);
builder.Services.AddHemouKnowledgeParsing(builder.Configuration);
builder.Services.AddHemouKnowledgeIntelligence(builder.Configuration);
builder.Services.AddHemouKnowledgeClassification(builder.Configuration);
builder.Services.AddHemouKnowledgeExtraction(builder.Configuration);
builder.Services.AddHemouKnowledgeRevisions(builder.Configuration);
builder.Services.AddHemouKnowledgeChunking(builder.Configuration);
builder.Services.AddHemouKnowledgeIngestion(builder.Configuration);
builder.Services.AddHemouKnowledgeQueries(builder.Configuration);
builder.Services.AddHemouRetrieval(builder.Configuration);
builder.Services.AddHemouHealth(builder.Configuration);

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

var ingestionOptions = app.Services.GetRequiredService<IOptions<IngestionOptions>>().Value;
if (ingestionOptions.EnableAdminEndpoints)
{
    if (!app.Environment.IsDevelopment())
        throw new InvalidOperationException("Hemou:Ingestion:EnableAdminEndpoints cannot be enabled outside the Development environment.");

    app.MapIngestionEndpoints();
    app.MapKnowledgeEndpoints();
    app.MapReviewEndpoints();
}

app.MapHealthEndpoints();

app.MapPost("/api/chat/stream", async (
    ChatRequest request,
    IMediator mediator,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<ChatSettings> chatSettings,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    var chat = chatSettings.Value;
    var ai = aiOptions.Value;

    StreamChatReplyResult result;
    try
    {
        result = await mediator.Send(
            new StreamChatReplyCommand(
                request.ConversationId,
                request.Message,
                chat.SystemPrompt,
                chat.MaxMessageLength,
                ai.ChatModel,
                ai.Temperature),
            ct);
    }
    catch (CommandValidationException ex)
    {
        return Results.ValidationProblem(ex.Errors);
    }

    if (result.IsCancelled)
        return Results.Empty;

    if (result.ProviderException is not null)
        return AiProviderUnavailable(result.ProviderException);

    return TypedResults.ServerSentEvents(
        StreamTokensAsync(result.Updates!, result.FirstToken, result.ModelId, logger, ct));
});

if (app.Services.GetRequiredService<IOptions<PersistenceOptions>>().Value.RunMigrationsOnStartup)
    app.Services.GetRequiredService<DbMigrationRunner>().RunMigrations();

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

static IResult AiProviderUnavailable(Exception ex) =>
    Results.Problem(
        detail: ex switch
        {
            HttpRequestException { StatusCode: null } => "AI provider is unreachable.",
            HttpRequestException { StatusCode: { } status } => $"AI provider returned {(int)status}.",
            _ => "AI provider failed to respond."
        },
        statusCode: StatusCodes.Status503ServiceUnavailable);

public partial class Program;
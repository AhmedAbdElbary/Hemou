using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Health;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Hemou.Api.Endpoints;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/health", async (
            SystemHealthService healthService,
            CancellationToken ct) =>
        {
            var report = await healthService.CheckAsync(ct);
            return string.Equals(report.Status, "Unhealthy", StringComparison.Ordinal)
                ? Results.Json(report, statusCode: StatusCodes.Status503ServiceUnavailable)
                : Results.Ok(report);
        }).AllowAnonymous();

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
                return Results.Problem(
                    detail: ex switch
                    {
                        HttpRequestException { StatusCode: null } => "AI provider is unreachable.",
                        HttpRequestException { StatusCode: { } status } => $"AI provider returned {(int)status}.",
                        _ => "AI provider failed to respond."
                    },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            if (sample.Count == 0 || sample[0].Vector.Length == 0)
                return Results.Problem(
                    detail: "AI provider returned an empty embedding.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);

            var actualDims = sample[0].Vector.Length;

            return actualDims != ai.EmbeddingDimensions
                ? Results.Problem($"Embedding dimension mismatch: configured {ai.EmbeddingDimensions}, model returned {actualDims}.")
                : Results.Ok(new { Service = "Hemou", ai.Provider, ai.ChatModel, ai.EmbeddingModel, Dimensions = actualDims });
        }).AllowAnonymous();
    }
}

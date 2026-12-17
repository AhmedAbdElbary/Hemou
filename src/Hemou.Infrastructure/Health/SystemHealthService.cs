using Dapper;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Health;

public sealed class SystemHealthService(
    IDbConnectionFactory connectionFactory,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IBlobStore blobStore,
    IngestionWorkerStatus workerStatus,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<HealthCheckOptions> healthOptions,
    IOptions<RuntimeOptions> runtimeOptions)
{
    private static readonly BlobHash ProbeHash = BlobHash.Parse(new string('0', 64));

    public async Task<SystemHealthReport> CheckAsync(CancellationToken cancellationToken)
    {
        var components = new Dictionary<string, ComponentHealth>(StringComparer.Ordinal);
        var dbHealthy = false;
        var queueDepth = 0;

        using (var dbCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            dbCts.CancelAfter(TimeSpan.FromSeconds(healthOptions.Value.DatabaseTimeoutSeconds));
            try
            {
                await using var conn = await connectionFactory.OpenConnectionAsync(dbCts.Token);
                _ = await conn.ExecuteScalarAsync<int>("SELECT 1;");
                dbHealthy = true;
                components["database"] = new ComponentHealth("Healthy");

                var hasVector = await conn.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM pg_extension WHERE extname = 'vector';");
                components["pgvector"] = hasVector > 0
                    ? new ComponentHealth("Healthy")
                    : new ComponentHealth("Degraded", "pgvector extension is not installed.");

                queueDepth = await conn.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM knowledge.ingestion_jobs WHERE status IN ('Queued', 'Running');");
                components["queueDepth"] = new ComponentHealth(
                    "Healthy",
                    Metrics: new Dictionary<string, object> { ["activeJobs"] = queueDepth });
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                components["database"] = new ComponentHealth("Unhealthy", "Database connection failed.");
                components["pgvector"] = new ComponentHealth("Unhealthy", "Database unavailable.");
                components["queueDepth"] = new ComponentHealth("Unhealthy", "Database unavailable.");
            }
        }

        components["ai"] = await CheckAiAsync(cancellationToken);
        components["blobStore"] = await CheckBlobStoreAsync(cancellationToken);
        if (runtimeOptions.Value.RunsWorker)
            components["workers"] = CheckWorkers();

        var overall = !dbHealthy
            ? "Unhealthy"
            : components.Values.Any(c => c.Status is "Degraded" or "Unhealthy")
                ? "Degraded"
                : "Healthy";

        return new SystemHealthReport(overall, components);
    }

    private async Task<ComponentHealth> CheckAiAsync(CancellationToken cancellationToken)
    {
        var ai = aiOptions.Value;
        using var aiCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        aiCts.CancelAfter(TimeSpan.FromSeconds(healthOptions.Value.AiTimeoutSeconds));

        try
        {
            var sample = await embeddingGenerator.GenerateAsync(["hemou-health-check"], cancellationToken: aiCts.Token);
            if (sample.Count == 0 || sample[0].Vector.Length == 0)
                return new ComponentHealth("Degraded", "AI provider returned an empty embedding.");

            var actualDims = sample[0].Vector.Length;
            return actualDims != ai.EmbeddingDimensions
                ? new ComponentHealth("Degraded", $"Embedding dimension mismatch: expected {ai.EmbeddingDimensions}, got {actualDims}.")
                : new ComponentHealth("Healthy", Metrics: new Dictionary<string, object>
                {
                    ["provider"] = ai.Provider,
                    ["chatModel"] = ai.ChatModel,
                    ["embeddingModel"] = ai.EmbeddingModel,
                    ["dimensions"] = actualDims
                });
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return new ComponentHealth("Degraded", "AI provider is unavailable.");
        }
    }

    private async Task<ComponentHealth> CheckBlobStoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            _ = await blobStore.ExistsAsync(ProbeHash, cancellationToken);
            return new ComponentHealth("Healthy");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return new ComponentHealth("Degraded", "Blob store probe failed.");
        }
    }

    private ComponentHealth CheckWorkers()
    {
        var metrics = new Dictionary<string, object>
        {
            ["enabled"] = workerStatus.IsEnabled,
            ["running"] = workerStatus.IsRunning
        };
        if (workerStatus.LastLoopHeartbeatUtc is { } hb)
            metrics["lastHeartbeatUtc"] = hb;

        return new ComponentHealth("Healthy", Metrics: metrics);
    }
}

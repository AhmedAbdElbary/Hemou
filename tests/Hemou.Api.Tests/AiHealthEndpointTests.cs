using System.Net;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;
using Microsoft.Extensions.AI;

namespace Hemou.Api.Tests;

public sealed class AiHealthEndpointTests
{
    [Fact]
    public async Task HealthAi_MatchingDimensions_Returns200OkWithMetadata()
    {
        using var factory = new HemouApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health/ai");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        Assert.Equal("Hemou", root.GetProperty("service").GetString());
        Assert.Equal("Ollama", root.GetProperty("provider").GetString());
        Assert.Equal("llama3.2:3b", root.GetProperty("chatModel").GetString());
        Assert.Equal("qwen3-embedding:0.6b", root.GetProperty("embeddingModel").GetString());
        Assert.Equal(1024, root.GetProperty("dimensions").GetInt32());
    }

    [Fact]
    public async Task HealthAi_DimensionMismatch_Returns500ProblemDetails()
    {
        using var factory = new HemouApiFactory();
        factory.EmbeddingGenerator.GenerateHandler = (_, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>([new Embedding<float>(new float[512])]));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health/ai");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "Embedding dimension mismatch: configured 1024, model returned 512.",
            doc.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task HealthAi_ProviderThrows_Returns503ProblemDetails()
    {
        using var factory = new HemouApiFactory();
        factory.EmbeddingGenerator.GenerateHandler = (_, _, _) =>
            throw new HttpRequestException("Upstream down", null, HttpStatusCode.BadGateway);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health/ai");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "AI provider at http://127.0.0.1:11434 returned 502 (BadGateway)",
            doc.RootElement.GetProperty("detail").GetString());
    }
}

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
            "AI provider returned 502.",
            doc.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task HealthAi_ZeroEmbeddings_Returns503ProblemDetails()
    {
        using var factory = new HemouApiFactory();
        factory.EmbeddingGenerator.GenerateHandler = (_, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>([]));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health/ai");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("AI provider returned an empty embedding.", doc.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task HealthAi_EmptyEmbeddingVector_Returns503ProblemDetails()
    {
        using var factory = new HemouApiFactory();
        factory.EmbeddingGenerator.GenerateHandler = (_, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>([new Embedding<float>(Array.Empty<float>())]));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health/ai");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("AI provider returned an empty embedding.", doc.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task HealthAi_ProviderFailure_NeverExposesInternalEndpointUrl()
    {
        const string internalHost = "internal-ollama.secret.corp";
        const string internalUrl = $"http://{internalHost}:11434";

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
            b.UseSetting("Hemou:Ai:Endpoint", internalUrl));
        baseFactory.EmbeddingGenerator.GenerateHandler = (_, _, _) =>
            throw new HttpRequestException($"Failed to connect to {internalUrl}");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health/ai");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain(internalHost, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(internalUrl, body, StringComparison.OrdinalIgnoreCase);
    }
}

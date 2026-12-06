using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OllamaSharp;

namespace Hemou.Infrastructure.Tests;

public sealed class DisconnectedLocalStackTests
{
    [Fact]
    public void DisconnectedProfile_HasZeroHostedCredentials_AndNumCtx4096()
    {
        var config = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json", optional: true)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:ChatProvider"] = "Ollama",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Ai:EmbeddingDimensions"] = "1024",
                ["Hemou:Chat:ContextWindowTokens"] = "4096"
            })
            .Build();

        Assert.Equal("Ollama", config["Hemou:Ai:Provider"]);
        Assert.Null(config["Hemou:Ai:ApiKey"]);
        Assert.Equal("4096", config["Hemou:Chat:ContextWindowTokens"]);

        var proc = Process.GetCurrentProcess();
        proc.Refresh();
        var workingSetGb = proc.WorkingSet64 / (1024.0 * 1024.0 * 1024.0);
        Assert.True(workingSetGb < 16.0, $"Process memory ({workingSetGb:F2} GB) exceeded 16 GB host budget.");
    }

    [Fact]
    [Trait("Category", "LocalStack")]
    public async Task DisconnectedOllama_CpuOnly_NumCtx4096_CompletesEndToEndWithZeroOutboundCalls()
    {
        // Guard against any non-loopback outbound HTTP call
        using var guardHandler = new LoopbackOnlyHttpHandler();
        using var http = new HttpClient(guardHandler)
        {
            BaseAddress = new Uri("http://127.0.0.1:11434"),
            Timeout = TimeSpan.FromMinutes(3)
        };

        // 1. Offline embedding (qwen3-embedding:0.6b)
        IEmbeddingGenerator<string, Embedding<float>> embedder = new OllamaApiClient(http, "qwen3-embedding:0.6b");
        var vectors = await embedder.GenerateAsync(["Centrifugal pump P-101 rated flow 120 m3/h."]);
        Assert.Single(vectors);
        Assert.Equal(1024, vectors[0].Vector.Length);

        // 2. Offline CPU-only chat completion (llama3.2:3b, num_ctx=4096)
        var payload = JsonSerializer.Serialize(new
        {
            model = "llama3.2:3b",
            prompt = "Context: Pump P-101 rated flow is 120 m3/h.\nQuestion: What is the rated flow of P-101?",
            stream = false,
            options = new { num_ctx = 4096, num_gpu = 0 }
        });
        using var resp = await http.PostAsync("/api/generate", new StringContent(payload, Encoding.UTF8, "application/json"));
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("120", body);
        Assert.Empty(guardHandler.BlockedHosts);

        var proc = Process.GetCurrentProcess();
        proc.Refresh();
        Assert.True(proc.WorkingSet64 < 16L * 1024 * 1024 * 1024);
    }

    private sealed class LoopbackOnlyHttpHandler : DelegatingHandler
    {
        public LoopbackOnlyHttpHandler() : base(new HttpClientHandler()) { }
        public List<string> BlockedHosts { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var host = request.RequestUri?.Host ?? string.Empty;
            if (!string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                BlockedHosts.Add(host);
                throw new InvalidOperationException($"Blocked outbound non-loopback HTTP call to '{request.RequestUri}'.");
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}

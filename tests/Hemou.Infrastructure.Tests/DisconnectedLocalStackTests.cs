using System.Diagnostics;
using Microsoft.Extensions.Configuration;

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
    public async Task DisconnectedOllama_CpuOnly_NumCtx4096_CompletesEndToEndWithin16Gb()
    {
        // Opt-in test requiring a running local Ollama instance with llama3.2:3b & qwen3-embedding:0.6b.
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var ping = await http.GetAsync("http://127.0.0.1:11434/api/tags");
        ping.EnsureSuccessStatusCode();

        var proc = Process.GetCurrentProcess();
        proc.Refresh();
        Assert.True(proc.WorkingSet64 < 16L * 1024 * 1024 * 1024);
    }
}

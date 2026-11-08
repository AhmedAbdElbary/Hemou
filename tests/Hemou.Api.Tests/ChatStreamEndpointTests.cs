using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;
using Microsoft.Extensions.AI;

namespace Hemou.Api.Tests;

public sealed class ChatStreamEndpointTests
{
    [Fact]
    public async Task Stream_ValidRequest_ReturnsExpectedSseSequenceAndExactJson()
    {
        using var factory = new HemouApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "conv-1", message = "Hi" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        var events = ParseSseEvents(body);

        Assert.Equal(3, events.Count);
        Assert.Equal(("delta", """{"type":"delta","content":"Hello ","modelId":"llama3.2:3b"}"""), events[0]);
        Assert.Equal(("delta", """{"type":"delta","content":"Hemou","modelId":"llama3.2:3b"}"""), events[1]);
        Assert.Equal(("done", """{"type":"done","content":null,"modelId":"llama3.2:3b"}"""), events[2]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Stream_EmptyOrWhitespaceMessage_Returns400ValidationProblem(string message)
    {
        using var factory = new HemouApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "conv-1", message });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        Assert.Equal(400, root.GetProperty("status").GetInt32());
        Assert.True(root.TryGetProperty("errors", out var errors));
        var msgErrors = errors.GetProperty("message");
        Assert.Equal(1, msgErrors.GetArrayLength());
        Assert.Equal("Message must be between 1 and 8000 characters.", msgErrors[0].GetString());
    }

    [Fact]
    public async Task Stream_MessageExceedingMaxLength_Returns400ValidationProblem()
    {
        using var factory = new HemouApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "conv-1", message = new string('a', 8001) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var msgErrors = doc.RootElement.GetProperty("errors").GetProperty("message");
        Assert.Equal("Message must be between 1 and 8000 characters.", msgErrors[0].GetString());
    }

    [Fact]
    public async Task Stream_ProviderFailsBeforeFirstToken_Returns503ProblemDetails()
    {
        using var factory = new HemouApiFactory();
        factory.ChatClient.StreamHandler = (_, _, _) => ThrowBeforeFirstTokenAsync();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "conv-1", message = "Hi" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(503, doc.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("AI provider is unreachable.", doc.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Stream_ProviderFailsMidStream_EmitsErrorEvent()
    {
        using var factory = new HemouApiFactory();
        factory.ChatClient.StreamHandler = (_, _, _) => ThrowMidStreamAsync();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "conv-1", message = "Hi" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var events = ParseSseEvents(await response.Content.ReadAsStringAsync());

        Assert.Equal(2, events.Count);
        Assert.Equal(("delta", """{"type":"delta","content":"First","modelId":"llama3.2:3b"}"""), events[0]);
        Assert.Equal(
            ("error", """{"type":"error","content":"The AI provider stopped responding. Please try again.","modelId":"llama3.2:3b"}"""),
            events[1]);
    }

    [Fact]
    public async Task Stream_ClientCancels_CancelsGracefullyWithoutErrorEvent()
    {
        using var factory = new HemouApiFactory();
        using var firstTokenRead = new ManualResetEventSlim(false);
        using var cts = new CancellationTokenSource();

        factory.ChatClient.StreamHandler = (_, _, ct) => CancelableStreamAsync(firstTokenRead, ct);
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/chat/stream")
        {
            Content = JsonContent.Create(new { conversationId = "conv-1", message = "Hi" })
        };

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream);

        var firstLine = await reader.ReadLineAsync(cts.Token);
        Assert.Equal("event: delta", firstLine);

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            while (await reader.ReadLineAsync(cts.Token) is not null)
            {
            }
        });
    }

    [Fact]
    public async Task Stream_ProviderFailures_NeverExposeInternalEndpointUrl()
    {
        const string internalHost = "internal-ollama.secret.corp";
        const string internalUrl = $"http://{internalHost}:11434";

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
            b.UseSetting("Hemou:Ai:Endpoint", internalUrl));
        baseFactory.ChatClient.StreamHandler = (_, _, _) => ThrowBeforeFirstTokenAsync();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "conv-1", message = "Hi" });
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain(internalHost, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(internalUrl, body, StringComparison.OrdinalIgnoreCase);
    }

    private static List<(string EventType, string Data)> ParseSseEvents(string body)
    {
        var result = new List<(string, string)>();
        var blocks = body.Split(["\r\n\r\n", "\n\n"], StringSplitOptions.RemoveEmptyEntries);
        foreach (var block in blocks)
        {
            string? eventType = null;
            string? data = null;
            foreach (var line in block.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("event: ", StringComparison.Ordinal))
                    eventType = line["event: ".Length..];
                else if (line.StartsWith("data: ", StringComparison.Ordinal))
                    data = line["data: ".Length..];
            }

            if (eventType is not null && data is not null)
                result.Add((eventType, data));
        }

        return result;
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> ThrowBeforeFirstTokenAsync()
    {
        await Task.Yield();
        throw new HttpRequestException("Connection refused");
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> ThrowMidStreamAsync()
    {
        await Task.Yield();
        yield return new ChatResponseUpdate(ChatRole.Assistant, "First");
        throw new InvalidOperationException("Stream aborted");
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> CancelableStreamAsync(
        ManualResetEventSlim firstTokenSent,
        [EnumeratorCancellation] CancellationToken ct)
    {
        yield return new ChatResponseUpdate(ChatRole.Assistant, "First");
        firstTokenSent.Set();
        await Task.Delay(Timeout.Infinite, ct);
    }
}

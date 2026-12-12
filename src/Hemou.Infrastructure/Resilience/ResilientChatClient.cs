using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Resilience;

public sealed class ResilientChatClient(
    IChatClient inner,
    HemouResiliencePipelines pipelines,
    IOptions<ResilienceOptions>? resilienceOptions = null) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        await pipelines.ChatPipeline.ExecuteAsync(
            async ct => await inner.GetResponseAsync(messages, options, ct),
            cancellationToken);

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var timeoutSeconds = Math.Max(1, resilienceOptions?.Value.RequestTimeoutSeconds ?? 15);
        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        streamCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var streamToken = streamCts.Token;

        var (enumerator, hasFirst) = await pipelines.ChatPipeline.ExecuteAsync(
            async ct =>
            {
                ct.ThrowIfCancellationRequested();
                // Pass whole-stream streamToken (not Polly's per-callback ct) so subsequent MoveNextAsync calls stay bounded
                var e = inner.GetStreamingResponseAsync(messages, options, streamToken).GetAsyncEnumerator(streamToken);
                try
                {
                    var moved = await e.MoveNextAsync();
                    return (e, moved);
                }
                catch
                {
                    await e.DisposeAsync();
                    throw;
                }
            },
            streamToken);

        await using (enumerator)
        {
            if (!hasFirst)
                yield break;

            yield return enumerator.Current;
            while (await enumerator.MoveNextAsync())
                yield return enumerator.Current;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType.IsInstanceOfType(this) ? this : inner.GetService(serviceType, serviceKey);

    public void Dispose() => inner.Dispose();
}

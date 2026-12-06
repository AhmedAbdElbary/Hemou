using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace Hemou.Infrastructure.Resilience;

public sealed class ResilientChatClient(
    IChatClient inner,
    HemouResiliencePipelines pipelines) : IChatClient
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
        var (enumerator, hasFirst) = await pipelines.ChatPipeline.ExecuteAsync(
            async ct =>
            {
                var e = inner.GetStreamingResponseAsync(messages, options, ct).GetAsyncEnumerator(ct);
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
            cancellationToken);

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

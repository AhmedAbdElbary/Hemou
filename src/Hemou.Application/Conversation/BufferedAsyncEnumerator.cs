using Microsoft.Extensions.AI;

namespace Hemou.Application.Conversation;

internal sealed class BufferedAsyncEnumerator(
    IReadOnlyList<ChatResponseUpdate> items,
    Exception? trailingException = null)
    : IAsyncEnumerator<ChatResponseUpdate>
{
    private int _index = -1;

    public ChatResponseUpdate Current => items[_index];

    public ValueTask<bool> MoveNextAsync()
    {
        _index++;
        if (_index < items.Count)
            return ValueTask.FromResult(true);
        if (trailingException is not null)
            throw trailingException;
        return ValueTask.FromResult(false);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

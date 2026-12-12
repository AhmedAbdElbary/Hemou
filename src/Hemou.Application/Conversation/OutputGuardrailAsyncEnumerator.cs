using System.Text;
using Hemou.Domain.Conversation;
using Microsoft.Extensions.AI;

namespace Hemou.Application.Conversation;

internal sealed class OutputGuardrailAsyncEnumerator(
    IAsyncEnumerator<ChatResponseUpdate> inner,
    IPromptGuardrail guardrail,
    string? systemPrompt,
    string? initialText) : IAsyncEnumerator<ChatResponseUpdate>
{
    private readonly StringBuilder _accumulated = new(initialText ?? string.Empty);
    private bool _blocked;

    public ChatResponseUpdate Current { get; private set; } = default!;

    public async ValueTask<bool> MoveNextAsync()
    {
        if (_blocked)
            return false;

        if (!await inner.MoveNextAsync())
            return false;

        var update = inner.Current;
        if (!string.IsNullOrEmpty(update.Text))
        {
            _accumulated.Append(update.Text);
            var verdict = guardrail.EvaluateOutput(_accumulated.ToString(), systemPrompt);
            if (verdict.Status == GuardrailStatus.Blocked)
            {
                _blocked = true;
                Current = new ChatResponseUpdate(ChatRole.Assistant, "\n[Response blocked by output safety guardrail.]");
                return true;
            }
        }

        Current = update;
        return true;
    }

    public ValueTask DisposeAsync() => inner.DisposeAsync();
}

using System.Text;

namespace Hemou.Infrastructure.Ai;

internal sealed class StreamingToolCallAccumulator
{
    private readonly StringBuilder _arguments = new();

    public string? Id { get; private set; }

    public string? Name { get; private set; }

    public void Append(ToolCallDto delta)
    {
        if (!string.IsNullOrEmpty(delta.Id))
            Id = delta.Id;

        if (!string.IsNullOrEmpty(delta.Function?.Name))
            Name = delta.Function.Name;

        if (!string.IsNullOrEmpty(delta.Function?.Arguments))
            _arguments.Append(delta.Function.Arguments);
    }

    public string GetArgumentsJson() => _arguments.ToString();
}

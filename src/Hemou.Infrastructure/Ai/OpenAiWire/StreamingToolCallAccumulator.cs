using System.Text;

namespace Hemou.Infrastructure.Ai;

internal sealed class StreamingToolCallAccumulator
{
    private readonly StringBuilder _id = new();
    private readonly StringBuilder _name = new();
    private readonly StringBuilder _arguments = new();

    public string? Id => _id.Length > 0 ? _id.ToString() : null;

    public string? Name => _name.Length > 0 ? _name.ToString() : null;

    public void Append(ToolCallDto delta)
    {
        if (!string.IsNullOrEmpty(delta.Id))
            _id.Append(delta.Id);

        if (!string.IsNullOrEmpty(delta.Function?.Name))
            _name.Append(delta.Function.Name);

        if (!string.IsNullOrEmpty(delta.Function?.Arguments))
            _arguments.Append(delta.Function.Arguments);
    }

    public string GetArgumentsJson() => _arguments.ToString();
}

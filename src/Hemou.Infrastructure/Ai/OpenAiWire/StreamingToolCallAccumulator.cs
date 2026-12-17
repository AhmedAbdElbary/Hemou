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
        AppendFragment(_id, delta.Id);
        AppendFragment(_name, delta.Function?.Name);

        if (!string.IsNullOrEmpty(delta.Function?.Arguments))
            _arguments.Append(delta.Function.Arguments);
    }

    public string GetArgumentsJson() => _arguments.ToString();

    private static void AppendFragment(StringBuilder target, string? fragment)
    {
        if (string.IsNullOrEmpty(fragment))
            return;

        if (target.Length > 0 && string.Equals(target.ToString(), fragment, StringComparison.Ordinal))
            return;

        target.Append(fragment);
    }
}

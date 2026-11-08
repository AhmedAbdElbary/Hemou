using Hemou.Domain.Knowledge.Formats;

namespace Hemou.Application.Knowledge.Formats;

public sealed record FormatDecision(
    bool IsSupported,
    FormatDefinition? Definition,
    UnsupportedReason? Reason)
{
    public static FormatDecision Supported(FormatDefinition definition) =>
        new(true, definition, null);

    public static FormatDecision Unsupported(UnsupportedReason reason) =>
        new(false, null, reason);
}

namespace Hemou.Application.Common;

public sealed class CommandValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("One or more command validation errors occurred.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

namespace Hemou.Domain.Knowledge.Formats;

public sealed record FormatDefinition(
    string Name,
    IReadOnlyCollection<string> Extensions,
    IReadOnlyCollection<string> MimeTypes,
    bool Enabled,
    long? MaxBytes,
    string? ParserName);

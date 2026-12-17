namespace Hemou.Application.Admin;

public sealed record AdminFormatDto(
    string Name,
    IReadOnlyList<string> Extensions,
    IReadOnlyList<string> MimeTypes,
    bool Enabled,
    long? MaxBytes,
    string? ParserName);

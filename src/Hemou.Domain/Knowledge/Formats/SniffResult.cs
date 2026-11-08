namespace Hemou.Domain.Knowledge.Formats;

public sealed record SniffResult(
    string DetectedMimeType,
    string DeclaredExtension,
    bool IsMismatch,
    string? Warning);

namespace Hemou.Application.Knowledge.Queries;

public sealed record DocumentSummaryDto(
    Guid Id,
    string Source,
    string ExternalId,
    string Title,
    string FileName,
    string Extension,
    string DetectedMimeType,
    long SizeBytes,
    string Level,
    string Status,
    string DocumentType,
    bool IsOutdated,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

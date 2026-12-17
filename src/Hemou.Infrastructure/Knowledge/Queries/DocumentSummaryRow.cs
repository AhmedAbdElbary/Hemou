namespace Hemou.Infrastructure.Knowledge.Queries;

internal sealed class DocumentSummaryRow
{
    public Guid Id { get; init; }
    public string Source { get; init; } = string.Empty;
    public string ExternalId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string Extension { get; init; } = string.Empty;
    public string DetectedMimeType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string Level { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string DocumentType { get; init; } = string.Empty;
    public bool IsOutdated { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime UpdatedAtUtc { get; init; }
}

namespace Hemou.Infrastructure.Knowledge.Queries;

internal sealed class DocumentDetailRow
{
    public Guid Id { get; init; }
    public string Source { get; init; } = string.Empty;
    public string ExternalId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string Extension { get; init; } = string.Empty;
    public string DeclaredMimeType { get; init; } = string.Empty;
    public string DetectedMimeType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string ContentHash { get; init; } = string.Empty;
    public string Level { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string DocumentType { get; init; } = string.Empty;
    public string MetadataJson { get; init; } = "{}";
    public string WarningsJson { get; init; } = "[]";
    public string? ParserName { get; init; }
    public string? ParserVersion { get; init; }
    public double? ClassificationConfidence { get; init; }
    public string? ClassificationMethod { get; init; }
    public string? ClassifierVersion { get; init; }
    public string? ExtractorVersion { get; init; }
    public Guid? RevisionGroupId { get; init; }
    public string? RevisionLabel { get; init; }
    public bool IsCurrentRevision { get; init; }
    public string? EmbeddingModel { get; init; }
    public string? IndexProfile { get; init; }
    public bool IsOutdated { get; init; }
    public string? ErrorMessage { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime UpdatedAtUtc { get; init; }
    public int Version { get; init; }
}

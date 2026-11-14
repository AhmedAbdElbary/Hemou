namespace Hemou.Infrastructure.Retrieval;

internal sealed class DocumentChunkRow
{
    public Guid Id { get; init; }
    public int Ordinal { get; init; }
    public string Content { get; init; } = string.Empty;
    public string LocatorJson { get; init; } = "{}";
    public string DocumentType { get; init; } = string.Empty;
    public bool IsCurrentRevision { get; init; }
    public int TokenCount { get; init; }
    public DateTime CreatedAtUtc { get; init; }
}

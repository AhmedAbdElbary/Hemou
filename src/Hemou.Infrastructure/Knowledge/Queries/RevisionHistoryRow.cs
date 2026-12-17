namespace Hemou.Infrastructure.Knowledge.Queries;

internal sealed class RevisionHistoryRow
{
    public Guid DocumentId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string? RevisionLabel { get; init; }
    public string Status { get; init; } = string.Empty;
    public bool IsCurrentRevision { get; init; }
    public DateTime CreatedAtUtc { get; init; }
}

namespace Hemou.Infrastructure.Knowledge.Queries;

internal sealed class ReviewItemRow
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public string DocumentTitle { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string DocumentType { get; init; } = string.Empty;
    public string? FieldName { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string? Reviewer { get; init; }
    public string? Decision { get; init; }
    public string? DecisionNote { get; init; }
    public string? CorrectedValue { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime? ResolvedAtUtc { get; init; }
}

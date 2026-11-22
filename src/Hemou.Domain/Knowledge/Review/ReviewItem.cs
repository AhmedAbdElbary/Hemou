using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge.Review;

public sealed class ReviewItem : AggregateRoot<Guid>
{
    private ReviewItem() : base(Guid.Empty)
    {
        Reason = string.Empty;
    }

    private ReviewItem(
        Guid id,
        Guid documentId,
        string? fieldName,
        string reason,
        DateTimeOffset nowUtc) : base(id)
    {
        DocumentId = documentId;
        FieldName = fieldName;
        Reason = reason;
        Status = ReviewStatus.Pending;
        CreatedAtUtc = nowUtc;
        Version = 1;
    }

    public Guid DocumentId { get; private set; }
    public string? FieldName { get; private set; }
    public string Reason { get; private set; }
    public ReviewStatus Status { get; private set; }
    public string? Reviewer { get; private set; }
    public ReviewDecision? Decision { get; private set; }
    public string? DecisionNote { get; private set; }
    public string? CorrectedValue { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? ResolvedAtUtc { get; private set; }
    public int Version { get; private set; }

    public static ReviewItem CreatePending(
        Guid id,
        Guid documentId,
        string? fieldName,
        string reason,
        DateTimeOffset? nowUtc = null)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("ReviewItem Id cannot be empty.", nameof(id));
        if (documentId == Guid.Empty)
            throw new ArgumentException("DocumentId cannot be empty.", nameof(documentId));
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        var normalizedField = string.IsNullOrWhiteSpace(fieldName) ? null : fieldName.Trim();
        return new ReviewItem(id, documentId, normalizedField, reason.Trim(), nowUtc ?? DateTimeOffset.UtcNow);
    }

    public void Resolve(
        ReviewDecision decision,
        string reviewer,
        string? correctedValue = null,
        string? decisionNote = null,
        DateTimeOffset? nowUtc = null)
    {
        if (Status != ReviewStatus.Pending)
            throw new InvalidOperationException($"ReviewItem '{Id}' is already resolved with status '{Status}'.");

        ArgumentException.ThrowIfNullOrWhiteSpace(reviewer);

        if (decision == ReviewDecision.Correct && string.IsNullOrWhiteSpace(correctedValue))
            throw new ArgumentException("CorrectedValue is required when decision is Correct.", nameof(correctedValue));

        Decision = decision;
        Reviewer = reviewer.Trim();
        DecisionNote = string.IsNullOrWhiteSpace(decisionNote) ? null : decisionNote.Trim();
        CorrectedValue = decision == ReviewDecision.Correct ? correctedValue!.Trim() : null;
        Status = decision switch
        {
            ReviewDecision.Accept => ReviewStatus.Accepted,
            ReviewDecision.Correct => ReviewStatus.Corrected,
            ReviewDecision.Reject => ReviewStatus.Rejected,
            _ => throw new ArgumentOutOfRangeException(nameof(decision))
        };
        ResolvedAtUtc = nowUtc ?? DateTimeOffset.UtcNow;
        Version++;
    }
}

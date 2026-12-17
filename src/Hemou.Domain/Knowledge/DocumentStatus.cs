namespace Hemou.Domain.Knowledge;

public enum DocumentStatus
{
    Pending,
    Indexed,
    NeedsReview,
    Unsupported,
    NeedsOcr,
    Failed,
    Deleted
}

namespace Hemou.Domain.Knowledge;

public enum DocumentStatus
{
    Pending,
    Indexed,
    Unsupported,
    NeedsOcr,
    Failed,
    Deleted
}

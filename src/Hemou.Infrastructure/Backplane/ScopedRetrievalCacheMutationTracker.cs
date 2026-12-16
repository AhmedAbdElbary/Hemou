using Hemou.Application.Common;

namespace Hemou.Infrastructure.Backplane;

public sealed class ScopedRetrievalCacheMutationTracker : IRetrievalCacheMutationTracker
{
    public bool IsDirty { get; private set; }

    public string? Reason { get; private set; }

    public void MarkDirty(string reason)
    {
        IsDirty = true;
        Reason = string.IsNullOrWhiteSpace(reason) ? "mutation" : reason;
    }

    public void Reset()
    {
        IsDirty = false;
        Reason = null;
    }
}

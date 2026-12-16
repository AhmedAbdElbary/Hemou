namespace Hemou.Application.Common;

public interface IRetrievalCacheMutationTracker
{
    bool IsDirty { get; }

    string? Reason { get; }

    void MarkDirty(string reason);

    void Reset();
}

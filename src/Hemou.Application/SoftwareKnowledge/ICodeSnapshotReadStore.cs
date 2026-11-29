using Hemou.Application.SoftwareKnowledge.Contracts;

namespace Hemou.Application.SoftwareKnowledge;

public interface ICodeSnapshotReadStore
{
    Task<CodeSnapshotSourceDto?> GetSourceAsync(
        GetCodeSnapshotSourceQuery query,
        CancellationToken cancellationToken = default);
}

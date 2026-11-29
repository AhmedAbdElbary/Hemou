using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class StubCodeSnapshotReadStore : ICodeSnapshotReadStore
{
    public Task<CodeSnapshotSourceDto?> GetSourceAsync(
        GetCodeSnapshotSourceQuery query,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<CodeSnapshotSourceDto?>(null);
}

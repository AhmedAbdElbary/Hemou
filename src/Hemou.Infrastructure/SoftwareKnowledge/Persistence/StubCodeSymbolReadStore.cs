using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class StubCodeSymbolReadStore : ICodeSymbolReadStore
{
    public Task<IReadOnlyList<CodeSymbolDto>> SearchAsync(
        SearchCodeSymbolsQuery query,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<CodeSymbolDto>>([]);
}

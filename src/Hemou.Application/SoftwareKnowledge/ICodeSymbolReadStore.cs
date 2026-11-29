using Hemou.Application.SoftwareKnowledge.Contracts;

namespace Hemou.Application.SoftwareKnowledge;

public interface ICodeSymbolReadStore
{
    Task<IReadOnlyList<CodeSymbolDto>> SearchAsync(
        SearchCodeSymbolsQuery query,
        CancellationToken cancellationToken = default);
}

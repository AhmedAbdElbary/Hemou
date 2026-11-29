using Hemou.Domain.SoftwareKnowledge;

namespace Hemou.Application.SoftwareKnowledge;

public interface IAstCodeParser
{
    bool CanParse(string language);

    Task<IReadOnlyList<SymbolDescriptor>> ParseAsync(
        string relativePath,
        string language,
        string content,
        CancellationToken cancellationToken = default);
}

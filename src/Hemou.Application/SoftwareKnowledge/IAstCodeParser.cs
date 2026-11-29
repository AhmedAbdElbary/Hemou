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

    async Task<AstParseResult> ParseDetailedAsync(
        string relativePath,
        string language,
        string content,
        CancellationToken cancellationToken = default)
    {
        var symbols = await ParseAsync(relativePath, language, content, cancellationToken);
        return new AstParseResult(symbols, HasErrors: false);
    }
}

using Hemou.Application.SoftwareKnowledge;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class DefaultAstCodeParserRegistry(IEnumerable<IAstCodeParser> parsers)
    : IAstCodeParserRegistry
{
    private readonly IReadOnlyList<IAstCodeParser> _parsers = parsers.ToArray();

    public IAstCodeParser? Resolve(string language)
    {
        if (string.IsNullOrWhiteSpace(language))
            return null;

        return _parsers.FirstOrDefault(p => p.CanParse(language));
    }
}

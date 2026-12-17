using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Application.Knowledge.Parsing;

public interface IDocumentParser
{
    string Name { get; }
    string Version { get; }
    bool CanParse(FormatDefinition format);
    Task<ParseOutcome> ParseAsync(Stream content, ParseRequest request, CancellationToken cancellationToken = default);
}

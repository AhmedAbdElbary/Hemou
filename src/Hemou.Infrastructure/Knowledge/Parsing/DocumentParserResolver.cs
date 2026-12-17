using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Formats;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed class DocumentParserResolver(
    IEnumerable<IDocumentParser> parsers,
    IOptions<FormatRegistryOptions> formatOptions) : IDocumentParserResolver
{
    public IDocumentParser? Resolve(FormatDefinition format)
    {
        ArgumentNullException.ThrowIfNull(format);

        var parser = parsers.FirstOrDefault(p => p.CanParse(format));
        return parser is null ? null : new GuardedDocumentParser(parser, formatOptions);
    }
}

using Hemou.Domain.Knowledge.Formats;

namespace Hemou.Application.Knowledge.Parsing;

public interface IDocumentParserResolver
{
    IDocumentParser? Resolve(FormatDefinition format);
}

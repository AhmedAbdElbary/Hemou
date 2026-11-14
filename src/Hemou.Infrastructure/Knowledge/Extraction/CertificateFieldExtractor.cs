using Hemou.Domain.Knowledge.Extraction;
using Hemou.Domain.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Infrastructure.Knowledge.Extraction;

public sealed class CertificateFieldExtractor(LabelPositionExtractor labelExtractor)
{
    public IReadOnlyList<ExtractedFieldInput> Extract(
        ParsedDocument document,
        DocumentTypeDefinition typeDef,
        IReadOnlySet<string> alreadyExtracted)
    {
        if (!string.Equals(typeDef.Name, "Certificate", StringComparison.OrdinalIgnoreCase))
            return [];

        return labelExtractor.Extract(document, typeDef, alreadyExtracted);
    }
}

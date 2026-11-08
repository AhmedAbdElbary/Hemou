using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Domain.Knowledge.Chunking;

public sealed class GenericDocumentClassifier : IDocumentClassifier
{
    public string Classify(ParsedDocument document, string fileName) => "Generic";
}

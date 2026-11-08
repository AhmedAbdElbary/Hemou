using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Domain.Knowledge.Chunking;

public interface IDocumentClassifier
{
    string Classify(ParsedDocument document, string fileName);
}

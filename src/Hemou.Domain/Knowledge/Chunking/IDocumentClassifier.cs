using Hemou.Domain.Knowledge.Classification;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Domain.Knowledge.Chunking;

public interface IDocumentClassifier
{
    string ClassifierVersion { get; }

    string Classify(ParsedDocument document, string fileName);

    Task<ClassificationResult> ClassifyAsync(
        ParsedDocument document,
        string fileName,
        CancellationToken cancellationToken = default);
}

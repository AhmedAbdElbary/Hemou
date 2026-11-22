using Hemou.Domain.Knowledge.Classification;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Domain.Knowledge.Chunking;

public sealed class GenericDocumentClassifier : IDocumentClassifier
{
    public string ClassifierVersion => "1.0.0";

    public string Classify(ParsedDocument document, string fileName) => "Generic";

    public Task<ClassificationResult> ClassifyAsync(
        ParsedDocument document,
        string fileName,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ClassificationResult(
            "Generic",
            0.0,
            ClassificationMethod.ConfigRule,
            "1.0.0",
            NeedsReview: false));
}

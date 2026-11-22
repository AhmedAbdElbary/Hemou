namespace Hemou.Domain.Knowledge.Classification;

public sealed record ClassificationResult(
    string DocumentType,
    double Confidence,
    ClassificationMethod Method,
    string ClassifierVersion,
    bool NeedsReview = false);

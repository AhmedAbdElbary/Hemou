using Hemou.Domain.Knowledge.Extraction;

namespace Hemou.Application.Knowledge.Extraction;

public sealed record ExtractionResult(
    IReadOnlyList<ExtractedFieldInput> Fields,
    string ExtractorVersion,
    bool NeedsReview,
    IReadOnlyList<string> ReviewReasons);

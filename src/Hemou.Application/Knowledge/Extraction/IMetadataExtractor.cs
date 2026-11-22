using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Application.Knowledge.Extraction;

public interface IMetadataExtractor
{
    string ExtractorVersion { get; }

    Task<ExtractionResult> ExtractAsync(
        ParsedDocument document,
        string documentType,
        string fileName,
        CancellationToken cancellationToken = default);
}

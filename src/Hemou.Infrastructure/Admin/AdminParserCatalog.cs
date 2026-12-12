using Hemou.Application.Admin;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Admin;

public sealed class AdminParserCatalog(
    IEnumerable<IDocumentParser> parsers,
    IOptions<IndexProfileOptions> indexProfiles,
    IOptions<AiProviderOptions> aiOptions) : IAdminParserCatalog
{
    private static readonly HashSet<string> WorkerParserNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Docx", "Xlsx", "Pptx", "DelimitedText", "StructuredData", "Html", "Email", "ZipArchive"
    };

    public bool IsKnownParser(string parserName) =>
        !string.IsNullOrWhiteSpace(parserName) &&
        (parsers.Any(p => string.Equals(p.Name, parserName, StringComparison.OrdinalIgnoreCase)) ||
         WorkerParserNames.Contains(parserName));

    public int? GetExpectedDimensionsForModel(string embeddingModel)
    {
        if (string.IsNullOrWhiteSpace(embeddingModel))
            return null;

        if (string.Equals(aiOptions.Value.EmbeddingModel, embeddingModel, StringComparison.OrdinalIgnoreCase))
            return aiOptions.Value.EmbeddingDimensions;

        foreach (var profile in indexProfiles.Value.Values)
        {
            if (string.Equals(profile.EmbeddingModel, embeddingModel, StringComparison.OrdinalIgnoreCase))
                return profile.EmbeddingDimensions;
        }

        return null;
    }
}

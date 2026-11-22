namespace Hemou.Domain.Retrieval;

public sealed record RetrievalFilter(
    string? DocumentType = null,
    string? Source = null,
    bool IncludeSuperseded = false,
    IReadOnlyDictionary<string, string>? MetadataPredicates = null)
{
    public static RetrievalFilter Default { get; } = new();

    public IReadOnlyDictionary<string, string> EffectiveMetadataPredicates { get; } =
        MetadataPredicates is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(MetadataPredicates, StringComparer.OrdinalIgnoreCase);
}

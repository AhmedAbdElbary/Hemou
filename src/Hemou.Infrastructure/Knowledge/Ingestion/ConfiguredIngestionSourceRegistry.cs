using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class ConfiguredIngestionSourceRegistry(IOptions<IngestionOptions> options) : IIngestionSourceRegistry
{
    public IngestionSourceDescriptor? Get(string sourceName)
    {
        var source = options.Value.Sources.FirstOrDefault(s =>
            string.Equals(s.Name, sourceName, StringComparison.Ordinal));

        return source is null ? null : Map(source);
    }

    public IReadOnlyList<IngestionSourceDescriptor> List() =>
        options.Value.Sources.Select(Map).ToList();

    private static IngestionSourceDescriptor Map(IngestionSourceOptions source) =>
        new(
            source.Name,
            Enum.TryParse<KnowledgeSourceKind>(source.Kind, ignoreCase: true, out var kind)
                ? kind
                : KnowledgeSourceKind.Document,
            source.RootPath,
            source.IndexProfile,
            source.AllowedPrincipals);
}

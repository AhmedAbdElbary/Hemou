using Hemou.Application.Admin;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class ConfiguredIngestionSourceRegistry(
    IOptions<IngestionOptions> options,
    IAdminConfigurationSnapshotProvider? snapshotProvider = null) : IIngestionSourceRegistry
{
    public IngestionSourceDescriptor? Get(string sourceName) =>
        List().FirstOrDefault(s => string.Equals(s.Name, sourceName, StringComparison.Ordinal));

    public IReadOnlyList<IngestionSourceDescriptor> List()
    {
        var snapshotSources = snapshotProvider?.Current.Sources;
        if (snapshotSources is { Count: > 0 })
        {
            return snapshotSources
                .Where(s => s.Enabled)
                .Select(s => new IngestionSourceDescriptor(
                    s.Name,
                    Enum.TryParse<KnowledgeSourceKind>(s.Kind, ignoreCase: true, out var kind) ? kind : KnowledgeSourceKind.Document,
                    s.RootPath,
                    s.IndexProfile,
                    s.AllowedPrincipals))
                .ToList();
        }

        return options.Value.Sources.Select(Map).ToList();
    }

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

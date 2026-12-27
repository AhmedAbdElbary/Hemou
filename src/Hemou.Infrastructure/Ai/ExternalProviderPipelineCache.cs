using Hemou.Application.Admin;
using Hemou.Infrastructure.Resilience;

namespace Hemou.Infrastructure.Ai;

/// <summary>
/// Caches per-provider resilience pipelines keyed by a stable provider-configuration fingerprint so that
/// admin snapshot refreshes with unchanged provider config keep the same rate-limit window and breaker state.
/// Entries whose config changed, or whose provider disappeared from the snapshot, are disposed.
/// </summary>
public sealed class ExternalProviderPipelineCache : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, (string Fingerprint, ExternalProviderPipeline Pipeline)> _entries = new(StringComparer.Ordinal);
    private long? _prunedVersion;

    public int Count
    {
        get
        {
            lock (_gate)
                return _entries.Count;
        }
    }

    public ExternalProviderPipeline GetOrCreate(
        AdminConfigurationSnapshot snapshot,
        AdminAiProviderDto provider,
        Func<AdminAiProviderDto, ExternalProviderPipeline> factory)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(factory);

        var fingerprint = Fingerprint(provider);
        lock (_gate)
        {
            if (_prunedVersion != snapshot.Version)
            {
                PruneMissingProviders(snapshot);
                _prunedVersion = snapshot.Version;
            }

            if (_entries.TryGetValue(provider.Id, out var existing))
            {
                if (string.Equals(existing.Fingerprint, fingerprint, StringComparison.Ordinal))
                    return existing.Pipeline;

                existing.Pipeline.Dispose();
            }

            var created = factory(provider);
            _entries[provider.Id] = (fingerprint, created);
            return created;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var entry in _entries.Values)
                entry.Pipeline.Dispose();
            _entries.Clear();
        }
    }

    private void PruneMissingProviders(AdminConfigurationSnapshot snapshot)
    {
        var activeIds = new HashSet<string>(
            (snapshot.AiProviders ?? []).Where(p => p.IsActive).Select(p => p.Id),
            StringComparer.Ordinal);

        foreach (var id in _entries.Keys.Where(id => !activeIds.Contains(id)).ToArray())
        {
            _entries[id].Pipeline.Dispose();
            _entries.Remove(id);
        }
    }

    private static string Fingerprint(AdminAiProviderDto provider) =>
        string.Join(
            "\u001f",
            provider.Id,
            provider.Provider,
            provider.Endpoint,
            provider.Model,
            provider.DeploymentName ?? string.Empty,
            provider.AuthScheme ?? string.Empty,
            provider.AuthHeaderName ?? string.Empty,
            provider.SecretRef ?? string.Empty,
            provider.MaxRequestsPerMinute?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            provider.IsExternal ? "1" : "0",
            provider.EmbeddingDimensions?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
}

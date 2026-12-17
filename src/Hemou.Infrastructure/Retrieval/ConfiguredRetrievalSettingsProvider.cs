using Hemou.Application.Retrieval;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval;

public sealed class ConfiguredRetrievalSettingsProvider(
    IOptions<IndexProfileOptions> profileOptions,
    IOptions<RetrievalOptions> retrievalOptions,
    IOptions<StructuredQueryOptions> structuredOptions,
    IOptions<QueryRouterOptions> routerOptions) : IRetrievalSettingsProvider
{
    public int GetStructuredMaxRows() => structuredOptions.Value.MaxRows;

    public RouterBranchSettings GetRouterBranchSettings() =>
        new(routerOptions.Value.MaxConcurrentBranches, routerOptions.Value.PerProfileCandidateLimit);

    public ProfileRetrievalSettings GetForProfile(string profileName)
    {
        if (string.IsNullOrWhiteSpace(profileName))
            throw new ArgumentException("Index profile name is required.", nameof(profileName));

        if (!profileOptions.Value.TryGetValue(profileName.Trim(), out var profile))
            throw new KeyNotFoundException($"Index profile '{profileName}' is not configured.");

        var r = profile.Retrieval;
        var global = retrievalOptions.Value;

        return new ProfileRetrievalSettings(
            r.VectorWeight,
            r.FtsWeight,
            r.RrfK > 0 ? r.RrfK : 60,
            r.CandidateLimit > 0 ? r.CandidateLimit : 40,
            r.FinalTopK > 0 ? r.FinalTopK : 10,
            string.IsNullOrWhiteSpace(r.HnswIterativeScanMode) ? "strict_order" : r.HnswIterativeScanMode.Trim(),
            r.HnswMaxScanTuples is > 0 ? r.HnswMaxScanTuples.Value : global.HnswIterativeScanMaxTuples,
            Math.Clamp(global.HnswEfSearch > 0 ? global.HnswEfSearch : 64, 1, 1000));
    }
}

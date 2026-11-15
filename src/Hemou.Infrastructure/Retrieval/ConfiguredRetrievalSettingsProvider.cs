using Hemou.Application.Retrieval;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval;

public sealed class ConfiguredRetrievalSettingsProvider(
    IOptions<IndexProfileOptions> profileOptions,
    IOptions<RetrievalOptions> retrievalOptions) : IRetrievalSettingsProvider
{
    public ProfileRetrievalSettings GetForProfile(string profileName)
    {
        if (string.IsNullOrWhiteSpace(profileName))
            throw new ArgumentException("Index profile name is required.", nameof(profileName));

        if (!profileOptions.Value.TryGetValue(profileName.Trim(), out var profile))
            throw new KeyNotFoundException($"Index profile '{profileName}' is not configured.");

        var r = profile.Retrieval;
        var global = retrievalOptions.Value;

        return new ProfileRetrievalSettings(
            r.VectorWeight > 0 ? r.VectorWeight : 1.0,
            r.FtsWeight > 0 ? r.FtsWeight : 1.0,
            r.RrfK > 0 ? r.RrfK : 60,
            r.CandidateLimit > 0 ? r.CandidateLimit : 40,
            r.FinalTopK > 0 ? r.FinalTopK : 10,
            string.IsNullOrWhiteSpace(r.HnswIterativeScanMode) ? "strict_order" : r.HnswIterativeScanMode.Trim(),
            r.HnswMaxScanTuples is > 0 ? r.HnswMaxScanTuples.Value : global.HnswIterativeScanMaxTuples,
            global.HnswEfSearch > 0 ? global.HnswEfSearch : 64);
    }
}

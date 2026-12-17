using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval;

public sealed class QueryRouterOptionsValidator : IValidateOptions<QueryRouterOptions>
{
    public ValidateOptionsResult Validate(string? name, QueryRouterOptions options)
    {
        if (options.LlmTimeoutSeconds is < 1 or > 60)
            return ValidateOptionsResult.Fail($"{QueryRouterOptions.SectionName}:LlmTimeoutSeconds must be between 1 and 60.");

        if (options.MaxConcurrentBranches is < 1 or > 8)
            return ValidateOptionsResult.Fail($"{QueryRouterOptions.SectionName}:MaxConcurrentBranches must be between 1 and 8.");

        if (options.PerProfileCandidateLimit is < 1 or > 500)
            return ValidateOptionsResult.Fail($"{QueryRouterOptions.SectionName}:PerProfileCandidateLimit must be between 1 and 500.");

        var profiles = options.EffectiveDefaultProfiles;
        if (profiles.Count == 0)
            return ValidateOptionsResult.Fail($"{QueryRouterOptions.SectionName}:DefaultProfiles must contain at least one profile.");

        var unknown = profiles.Where(p => !QueryRouterOptions.SupportedProfiles.Contains(p, StringComparer.Ordinal)).ToArray();
        if (unknown.Length > 0)
        {
            return ValidateOptionsResult.Fail(
                $"{QueryRouterOptions.SectionName}:DefaultProfiles contains unsupported profile(s): {string.Join(", ", unknown)}. " +
                $"Allowed: {string.Join(", ", QueryRouterOptions.SupportedProfiles)}.");
        }

        return ValidateOptionsResult.Success;
    }
}

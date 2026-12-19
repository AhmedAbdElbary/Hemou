using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval;

public sealed class GraphRagOptionsValidator : IValidateOptions<GraphRagOptions>
{
    public ValidateOptionsResult Validate(string? name, GraphRagOptions options)
    {
        if (options.DefaultDepth is < 1 or > 10)
            return ValidateOptionsResult.Fail($"{GraphRagOptions.SectionName}:DefaultDepth must be between 1 and 10.");

        if (options.MaxSeeds is < 1 or > 10)
            return ValidateOptionsResult.Fail($"{GraphRagOptions.SectionName}:MaxSeeds must be between 1 and 10.");

        if (options.MaxEvidenceHits is < 1 or > 50)
            return ValidateOptionsResult.Fail($"{GraphRagOptions.SectionName}:MaxEvidenceHits must be between 1 and 50.");

        return ValidateOptionsResult.Success;
    }
}

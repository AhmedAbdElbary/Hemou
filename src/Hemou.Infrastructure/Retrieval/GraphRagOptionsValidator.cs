using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval;

public sealed class GraphRagOptionsValidator : IValidateOptions<GraphRagOptions>
{
    public ValidateOptionsResult Validate(string? name, GraphRagOptions options)
    {
        if (options.DefaultMaxDepth is < 1 or > 10)
            return ValidateOptionsResult.Fail($"{GraphRagOptions.SectionName}:DefaultMaxDepth must be between 1 and 10.");

        if (options.MaxSeeds is < 1 or > 10)
            return ValidateOptionsResult.Fail($"{GraphRagOptions.SectionName}:MaxSeeds must be between 1 and 10.");

        if (options.MaxExpandedChunks is < 1 or > 50)
            return ValidateOptionsResult.Fail($"{GraphRagOptions.SectionName}:MaxExpandedChunks must be between 1 and 50.");

        return ValidateOptionsResult.Success;
    }
}

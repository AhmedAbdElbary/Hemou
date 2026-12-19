using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

public sealed class ServiceGraphOptionsValidator : IValidateOptions<ServiceGraphOptions>
{
    public ValidateOptionsResult Validate(string? name, ServiceGraphOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Organization))
            return ValidateOptionsResult.Fail($"{ServiceGraphOptions.SectionName}:Organization is required.");

        if (options.ServiceAliases is null ||
            options.ServiceAliases.Any(a => string.IsNullOrWhiteSpace(a.Key) || string.IsNullOrWhiteSpace(a.Value)))
        {
            return ValidateOptionsResult.Fail($"{ServiceGraphOptions.SectionName}:ServiceAliases entries must be non-empty.");
        }

        if (options.MaxSourceFileBytes <= 0 ||
            options.MaxFilesPerSlice <= 0 ||
            options.MaxEdgesPerSlice <= 0 ||
            options.MaxTraversalDepth <= 0 ||
            options.MaxExpandedNodes <= 0 ||
            options.MaxExpandedEdges <= 0 ||
            options.TraversalTimeoutMs <= 0)
        {
            return ValidateOptionsResult.Fail($"{ServiceGraphOptions.SectionName} limits and timeouts must be positive.");
        }

        if (options.MaxSourceFileBytes > 16_777_216)
            return ValidateOptionsResult.Fail($"{ServiceGraphOptions.SectionName}:MaxSourceFileBytes must be <= 16 MiB.");

        if (options.MaxFilesPerSlice > 100_000 || options.MaxEdgesPerSlice > 500_000)
            return ValidateOptionsResult.Fail($"{ServiceGraphOptions.SectionName}:MaxFilesPerSlice must be <= 100000 and MaxEdgesPerSlice <= 500000.");

        if (options.MaxTraversalDepth > 8)
            return ValidateOptionsResult.Fail($"{ServiceGraphOptions.SectionName}:MaxTraversalDepth must be <= 8.");

        if (options.MaxExpandedNodes > 10_000 || options.MaxExpandedEdges > 50_000)
            return ValidateOptionsResult.Fail($"{ServiceGraphOptions.SectionName}:MaxExpandedNodes must be <= 10000 and MaxExpandedEdges <= 50000.");

        if (options.TraversalTimeoutMs > 30_000)
            return ValidateOptionsResult.Fail($"{ServiceGraphOptions.SectionName}:TraversalTimeoutMs must be <= 30000.");

        return ValidateOptionsResult.Success;
    }
}
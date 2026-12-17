using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

public sealed class ApiContractParsingOptionsValidator : IValidateOptions<ApiContractParsingOptions>
{
    public ValidateOptionsResult Validate(string? name, ApiContractParsingOptions options)
    {
        if (options.MaxSchemaDepth <= 0 ||
            options.MaxSpecFileBytes <= 0 ||
            options.MaxReferencedFiles <= 0 ||
            options.MaxTotalReferencedBytes <= 0 ||
            options.MaxExpandedNodes <= 0 ||
            options.ParseTimeoutSeconds <= 0)
        {
            return ValidateOptionsResult.Fail($"{ApiContractParsingOptions.SectionName} limits and timeouts must be positive.");
        }

        if (options.MaxSchemaDepth > 256)
            return ValidateOptionsResult.Fail($"{ApiContractParsingOptions.SectionName}:MaxSchemaDepth must be <= 256.");

        if (options.ParseTimeoutSeconds > 300)
            return ValidateOptionsResult.Fail($"{ApiContractParsingOptions.SectionName}:ParseTimeoutSeconds must be <= 300.");

        if (options.MaxTotalReferencedBytes < options.MaxSpecFileBytes)
        {
            return ValidateOptionsResult.Fail(
                $"{ApiContractParsingOptions.SectionName}:MaxTotalReferencedBytes must be >= MaxSpecFileBytes.");
        }

        return ValidateOptionsResult.Success;
    }
}
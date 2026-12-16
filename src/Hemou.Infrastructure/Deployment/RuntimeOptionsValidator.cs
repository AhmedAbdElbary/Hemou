using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Deployment;

public sealed class RuntimeOptionsValidator : IValidateOptions<RuntimeOptions>
{
    public ValidateOptionsResult Validate(string? name, RuntimeOptions options)
    {
        if (!Enum.IsDefined(options.Role))
        {
            return ValidateOptionsResult.Fail(
                $"{RuntimeOptions.SectionName}:{nameof(RuntimeOptions.Role)} has unsupported value '{options.Role}'. Expected All, Api, or Worker.");
        }

        return ValidateOptionsResult.Success;
    }
}

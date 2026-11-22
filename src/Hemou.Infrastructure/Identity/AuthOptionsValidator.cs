using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Identity;

public sealed class AuthOptionsValidator : IValidateOptions<AuthOptions>
{
    public ValidateOptionsResult Validate(string? name, AuthOptions options)
    {
        var hasAuthority = !string.IsNullOrWhiteSpace(options.Authority);
        var hasValidIssuers = options.ValidIssuers is { Length: > 0 } &&
                              options.ValidIssuers.Any(i => !string.IsNullOrWhiteSpace(i));

        if (!hasAuthority && !hasValidIssuers)
        {
            return ValidateOptionsResult.Fail(
                "Hemou:Auth requires either 'Authority' or at least one 'ValidIssuers' entry.");
        }

        return ValidateOptionsResult.Success;
    }
}

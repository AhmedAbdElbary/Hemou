using Hemou.Application.Identity.Contracts;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Identity;

public sealed class OptionsComplianceSettingsProvider(IOptions<ComplianceOptions> options)
    : IComplianceSettingsProvider
{
    public ComplianceSettings GetSettings()
    {
        var value = options.Value;
        return new ComplianceSettings(value.AccessReviewExportEnabled, value.RetentionPolicyVersion);
    }
}

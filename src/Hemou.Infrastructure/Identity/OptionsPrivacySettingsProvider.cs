using Hemou.Application.Identity.Contracts;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Identity;

public sealed class OptionsPrivacySettingsProvider(IOptions<PrivacyOptions> options) : IPrivacySettingsProvider
{
    public PrivacySettingsDto GetSettings()
    {
        var opts = options.Value;
        return new PrivacySettingsDto(
            opts.DsrExportMaxAgeHours,
            opts.DsrRecordRetentionDays,
            opts.AuditTombstoneReasonCode);
    }
}

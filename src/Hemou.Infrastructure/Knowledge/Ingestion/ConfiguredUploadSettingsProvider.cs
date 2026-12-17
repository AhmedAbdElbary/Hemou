using Hemou.Application.Admin;
using Hemou.Application.Knowledge;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class ConfiguredUploadSettingsProvider(
    IOptions<IngestionOptions> options,
    IAdminConfigurationSnapshotProvider? snapshotProvider = null)
    : IUploadSettingsProvider
{
    public UploadSettings GetSettings()
    {
        var opts = options.Value;
        var maxBytes = snapshotProvider?.Current.Settings?.MaxUploadBytes ?? opts.MaxUploadBytes;
        return new UploadSettings(
            maxBytes,
            opts.UploadDefaultPrincipals);
    }
}

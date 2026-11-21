using Hemou.Application.Knowledge;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class ConfiguredUploadSettingsProvider(IOptions<IngestionOptions> options)
    : IUploadSettingsProvider
{
    public UploadSettings GetSettings()
    {
        var opts = options.Value;
        return new UploadSettings(
            opts.MaxUploadBytes,
            opts.UploadDefaultPrincipals);
    }
}

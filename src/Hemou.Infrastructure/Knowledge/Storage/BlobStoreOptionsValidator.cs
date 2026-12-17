using Hemou.Infrastructure.Deployment;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Storage;

public sealed class BlobStoreOptionsValidator(
    IOptions<RuntimeOptions>? runtimeOptions = null) : IValidateOptions<BlobStoreOptions>
{
    public ValidateOptionsResult Validate(string? name, BlobStoreOptions options)
    {
        if (string.Equals(options.Provider, "LocalFileSystem", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(options.LocalRootPath))
                return ValidateOptionsResult.Fail($"{BlobStoreOptions.SectionName}:LocalRootPath is required when Provider is LocalFileSystem.");

            var role = runtimeOptions?.Value.Role ?? RuntimeRole.All;
            if (role != RuntimeRole.All && !options.AllowSharedLocalVolumeInSplitRole)
            {
                return ValidateOptionsResult.Fail(
                    $"{BlobStoreOptions.SectionName}:Provider 'LocalFileSystem' is not permitted in split-role mode (Hemou:Runtime:Role={role}) because API and Worker processes would not share blobs. Configure {BlobStoreOptions.SectionName}:Provider='S3' or explicitly set {BlobStoreOptions.SectionName}:AllowSharedLocalVolumeInSplitRole=true when mounting a shared volume across API and Worker.");
            }

            return ValidateOptionsResult.Success;
        }

        if (string.Equals(options.Provider, "S3", StringComparison.Ordinal))
        {
            if (options.S3 is null ||
                string.IsNullOrWhiteSpace(options.S3.ServiceUrl) ||
                string.IsNullOrWhiteSpace(options.S3.BucketName) ||
                string.IsNullOrWhiteSpace(options.S3.AccessKey) ||
                string.IsNullOrWhiteSpace(options.S3.SecretKey))
            {
                return ValidateOptionsResult.Fail($"{BlobStoreOptions.SectionName}:S3 (ServiceUrl, BucketName, AccessKey, SecretKey) is required when Provider is S3.");
            }

            return ValidateOptionsResult.Success;
        }

        return ValidateOptionsResult.Fail($"Unsupported {BlobStoreOptions.SectionName}:Provider '{options.Provider}'. Expected LocalFileSystem or S3.");
    }
}

using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed class ArchiveOptionsValidator : IValidateOptions<ArchiveOptions>
{
    public ValidateOptionsResult Validate(string? name, ArchiveOptions options)
    {
        var errors = new List<string>();

        if (options.MaxDepth is < 1 or > 20)
            errors.Add("Hemou:Archives:MaxDepth must be between 1 and 20.");
        if (options.MaxEntryCount <= 0)
            errors.Add("Hemou:Archives:MaxEntryCount must be greater than 0.");
        if (options.MaxUncompressedBytes < 1024)
            errors.Add("Hemou:Archives:MaxUncompressedBytes must be at least 1024 bytes.");
        if (options.MaxCompressionRatio < 1.0)
            errors.Add("Hemou:Archives:MaxCompressionRatio must be at least 1.0.");

        return errors.Count > 0
            ? ValidateOptionsResult.Fail(errors)
            : ValidateOptionsResult.Success;
    }
}

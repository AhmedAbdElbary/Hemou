using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ocr;

public sealed class OcrOptionsValidator : IValidateOptions<OcrOptions>
{
    public ValidateOptionsResult Validate(string? name, OcrOptions options)
    {
        var errors = new List<string>();

        if (options.Concurrency is < 1 or > 16)
            errors.Add("Hemou:Ocr:Concurrency must be between 1 and 16.");
        if (options.PerPageTimeoutSeconds <= 0)
            errors.Add("Hemou:Ocr:PerPageTimeoutSeconds must be greater than 0.");
        if (options.PerDocumentTimeoutSeconds <= 0)
            errors.Add("Hemou:Ocr:PerDocumentTimeoutSeconds must be greater than 0.");
        if (options.MaxPixels <= 0)
            errors.Add("Hemou:Ocr:MaxPixels must be greater than 0.");
        if (options.MaxPages <= 0)
            errors.Add("Hemou:Ocr:MaxPages must be greater than 0.");

        if (options.Enabled)
        {
            if (string.IsNullOrWhiteSpace(options.Endpoint) || !Uri.TryCreate(options.Endpoint, UriKind.Absolute, out _))
                errors.Add("Hemou:Ocr:Endpoint must be a valid absolute URI when OCR is enabled.");
            if (options.Languages is null || options.Languages.Length == 0)
                errors.Add("Hemou:Ocr:Languages must contain at least one language when OCR is enabled.");
        }

        return errors.Count > 0
            ? ValidateOptionsResult.Fail(errors)
            : ValidateOptionsResult.Success;
    }
}

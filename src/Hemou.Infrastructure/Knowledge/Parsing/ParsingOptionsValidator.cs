using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed class ParsingOptionsValidator : IValidateOptions<ParsingOptions>
{
    public ValidateOptionsResult Validate(string? name, ParsingOptions options)
    {
        var errors = new List<string>();

        if (options.MaxTableRows <= 0)
            errors.Add("Hemou:Parsing:MaxTableRows must be greater than 0.");
        if (options.MaxSpreadsheetCells <= 0)
            errors.Add("Hemou:Parsing:MaxSpreadsheetCells must be greater than 0.");
        if (options.MaxEmailAttachments <= 0)
            errors.Add("Hemou:Parsing:MaxEmailAttachments must be greater than 0.");
        if (options.MaxExpandedOfficeBytes < 1024)
            errors.Add("Hemou:Parsing:MaxExpandedOfficeBytes must be at least 1024 bytes.");
        if (options.WorkerCpuLimit <= 0)
            errors.Add("Hemou:Parsing:WorkerCpuLimit must be greater than 0.");
        if (options.WorkerMemoryMb < 64)
            errors.Add("Hemou:Parsing:WorkerMemoryMb must be at least 64 MB.");
        if (options.WorkerTimeoutSeconds <= 0)
            errors.Add("Hemou:Parsing:WorkerTimeoutSeconds must be greater than 0.");
        if (options.TempStorageQuotaMb < 16)
            errors.Add("Hemou:Parsing:TempStorageQuotaMb must be at least 16 MB.");

        return errors.Count > 0
            ? ValidateOptionsResult.Fail(errors)
            : ValidateOptionsResult.Success;
    }
}

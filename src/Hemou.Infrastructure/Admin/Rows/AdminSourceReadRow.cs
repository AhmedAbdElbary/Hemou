namespace Hemou.Infrastructure.Admin;

internal sealed class AdminSourceReadRow
{
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string RootPath { get; set; } = string.Empty;
    public string IndexProfile { get; set; } = string.Empty;
    public string[] AllowedPrincipals { get; set; } = [];
    public bool Enabled { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public bool AllowExternalAiEgress { get; set; }
    public string DataClassification { get; set; } = "Internal";
    public bool PiiRedactionBeforeExternal { get; set; } = true;
}

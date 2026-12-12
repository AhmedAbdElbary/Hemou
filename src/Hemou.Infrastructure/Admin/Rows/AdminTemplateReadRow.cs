namespace Hemou.Infrastructure.Admin;

internal sealed class AdminTemplateReadRow
{
    public string Id { get; set; } = string.Empty;
    public string DocumentType { get; set; } = string.Empty;
    public string SignatureRulesJson { get; set; } = "[]";
    public string ZonesJson { get; set; } = "[]";
}

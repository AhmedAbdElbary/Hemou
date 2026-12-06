namespace Hemou.Infrastructure.Admin;

internal sealed class AdminDocTypeReadRow
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ClassifierRulesJson { get; set; } = "[]";
    public string FieldsJson { get; set; } = "[]";
}

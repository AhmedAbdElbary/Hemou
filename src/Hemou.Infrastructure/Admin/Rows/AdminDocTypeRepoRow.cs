namespace Hemou.Infrastructure.Admin;

internal sealed class AdminDocTypeRepoRow
{
    public string Description { get; set; } = string.Empty;
    public string RulesJson { get; set; } = "[]";
    public string FieldsJson { get; set; } = "[]";
}

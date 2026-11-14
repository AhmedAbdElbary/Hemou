namespace Hemou.Infrastructure.Knowledge.Revisions;

public sealed class RevisionOptions
{
    public const string SectionName = "Hemou:DocumentIntelligence:Revisions";

    public Dictionary<string, string> IdentityKeyRules { get; init; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Drawing"] = "drawing_number",
        ["TechnicalSpecification"] = "spec_number",
        ["Certificate"] = "certificate_number"
    };

    public string[][] Schemes { get; init; } =
    [
        ["P01", "P02", "C01", "C02"]
    ];
}

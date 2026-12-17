namespace Hemou.CorpusGenerator;

public sealed record TitleBlockTemplateSpec(
    string TemplateId,
    double PageWidth,
    double PageHeight,
    string SignatureText,
    IReadOnlyDictionary<string, CorpusFieldZone> Zones)
{
    public static TitleBlockTemplateSpec IsoA3Standard { get; } = new(
        TemplateId: "iso-a3-standard",
        PageWidth: 1190.0,
        PageHeight: 842.0,
        SignatureText: "TEMPLATE:ISO-A3-STD",
        Zones: new Dictionary<string, CorpusFieldZone>(StringComparer.OrdinalIgnoreCase)
        {
            ["drawing_number"] = new("drawing_number", 1, 0.72, 0.04, 0.90, 0.09),
            ["revision"] = new("revision", 1, 0.90, 0.04, 0.97, 0.09),
            ["drawing_title"] = new("drawing_title", 1, 0.52, 0.09, 0.97, 0.16),
            ["project_code"] = new("project_code", 1, 0.52, 0.04, 0.62, 0.09),
            ["discipline"] = new("discipline", 1, 0.62, 0.04, 0.72, 0.09),
            ["scale"] = new("scale", 1, 0.52, 0.16, 0.64, 0.20),
            ["sheet"] = new("sheet", 1, 0.64, 0.16, 0.76, 0.20),
            ["issue_date"] = new("issue_date", 1, 0.76, 0.16, 0.97, 0.20),
            ["drawn_by"] = new("drawn_by", 1, 0.52, 0.20, 0.67, 0.24),
            ["checked_by"] = new("checked_by", 1, 0.67, 0.20, 0.82, 0.24),
            ["approved_by"] = new("approved_by", 1, 0.82, 0.20, 0.97, 0.24),
            ["equipment_tag"] = new("equipment_tag", 1, 0.52, 0.24, 0.76, 0.28)
        });

    public static TitleBlockTemplateSpec AnsiBCompact { get; } = new(
        TemplateId: "ansi-b-compact",
        PageWidth: 1224.0,
        PageHeight: 792.0,
        SignatureText: "TEMPLATE:ANSI-B-COMPACT",
        Zones: new Dictionary<string, CorpusFieldZone>(StringComparer.OrdinalIgnoreCase)
        {
            ["drawing_number"] = new("drawing_number", 1, 0.68, 0.03, 0.88, 0.08),
            ["revision"] = new("revision", 1, 0.88, 0.03, 0.97, 0.08),
            ["drawing_title"] = new("drawing_title", 1, 0.68, 0.08, 0.97, 0.14),
            ["project_code"] = new("project_code", 1, 0.50, 0.03, 0.68, 0.08),
            ["discipline"] = new("discipline", 1, 0.50, 0.08, 0.68, 0.14),
            ["scale"] = new("scale", 1, 0.50, 0.14, 0.64, 0.19),
            ["sheet"] = new("sheet", 1, 0.64, 0.14, 0.78, 0.19),
            ["issue_date"] = new("issue_date", 1, 0.78, 0.14, 0.97, 0.19),
            ["drawn_by"] = new("drawn_by", 1, 0.50, 0.19, 0.66, 0.24),
            ["checked_by"] = new("checked_by", 1, 0.66, 0.19, 0.82, 0.24),
            ["approved_by"] = new("approved_by", 1, 0.82, 0.19, 0.97, 0.24),
            ["equipment_tag"] = new("equipment_tag", 1, 0.50, 0.24, 0.74, 0.28)
        });
}

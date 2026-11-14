using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Extraction;

public sealed class ExtractionOptions
{
    public const string SectionName = "Hemou:DocumentIntelligence:Extraction";

    public string ExtractorVersion { get; init; } = "1.0.0";

    public bool EnableLlmFallback { get; init; } = true;

    [Range(100, 20_000)]
    public int LlmMaxInputChars { get; init; } = 1500;

    [Range(1, 120)]
    public int LlmTimeoutSeconds { get; init; } = 10;

    public Dictionary<string, string[]> LabelSynonyms { get; init; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["drawing_number"] = ["DWG NO:", "DRAWING NO:", "DWG NUMBER:"],
        ["revision"] = ["REV:", "REVISION:"],
        ["drawing_title"] = ["TITLE:", "DRAWING TITLE:"],
        ["project_code"] = ["PROJECT:", "PROJECT CODE:"],
        ["discipline"] = ["DISC:", "DISCIPLINE:"],
        ["scale"] = ["SCALE:"],
        ["sheet"] = ["SHEET:"],
        ["issue_date"] = ["DATE:", "ISSUE DATE:"],
        ["drawn_by"] = ["DRAWN BY:"],
        ["checked_by"] = ["CHECKED BY:"],
        ["approved_by"] = ["APPROVED BY:"],
        ["equipment_tag"] = ["TAG:", "EQUIPMENT TAG:"],
        ["spec_number"] = ["Specification Number:", "SPEC NO:"],
        ["effective_date"] = ["Effective Date:", "DATE:"],
        ["certificate_number"] = ["Certificate Number:", "CERT NO:"],
        ["certificate_type"] = ["Certificate Type:"],
        ["issuer"] = ["Issuer:"],
        ["standard"] = ["Standard:"],
        ["material_grade"] = ["Material Grade:"],
        ["heat_lot_number"] = ["Heat / Lot Number:", "Heat Number:"],
        ["inspector_name"] = ["Inspector:"],
        ["expiry_date"] = ["Expiry Date:"]
    };
}

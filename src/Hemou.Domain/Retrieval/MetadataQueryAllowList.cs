namespace Hemou.Domain.Retrieval;

public static class MetadataQueryAllowList
{
    private static readonly Dictionary<string, Dictionary<string, MetadataFieldType>> FieldsByType =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Drawing"] = new(StringComparer.OrdinalIgnoreCase)
            {
                ["drawing_number"] = MetadataFieldType.Identifier,
                ["revision"] = MetadataFieldType.Identifier,
                ["drawing_title"] = MetadataFieldType.String,
                ["project_code"] = MetadataFieldType.Identifier,
                ["discipline"] = MetadataFieldType.String,
                ["scale"] = MetadataFieldType.String,
                ["sheet"] = MetadataFieldType.String,
                ["issue_date"] = MetadataFieldType.Date,
                ["equipment_tag"] = MetadataFieldType.Identifier
            },
            ["TechnicalSpecification"] = new(StringComparer.OrdinalIgnoreCase)
            {
                ["spec_number"] = MetadataFieldType.Identifier,
                ["revision"] = MetadataFieldType.Identifier,
                ["project_code"] = MetadataFieldType.Identifier,
                ["effective_date"] = MetadataFieldType.Date
            },
            ["Certificate"] = new(StringComparer.OrdinalIgnoreCase)
            {
                ["certificate_number"] = MetadataFieldType.Identifier,
                ["certificate_type"] = MetadataFieldType.String,
                ["issuer"] = MetadataFieldType.String,
                ["standard"] = MetadataFieldType.String,
                ["material_grade"] = MetadataFieldType.String,
                ["heat_lot_number"] = MetadataFieldType.Identifier,
                ["issue_date"] = MetadataFieldType.Date,
                ["expiry_date"] = MetadataFieldType.Date
            },
            ["Generic"] = new(StringComparer.OrdinalIgnoreCase)
        };

    public static bool IsAllowedDocumentType(string? documentType) =>
        string.IsNullOrWhiteSpace(documentType) || FieldsByType.ContainsKey(documentType.Trim());

    public static bool TryResolveField(
        string? documentType,
        string fieldName,
        out string canonicalFieldName,
        out MetadataFieldType fieldType)
    {
        canonicalFieldName = string.Empty;
        fieldType = MetadataFieldType.String;

        if (string.IsNullOrWhiteSpace(fieldName))
            return false;

        var trimmedField = fieldName.Trim();

        if (!string.IsNullOrWhiteSpace(documentType))
        {
            if (!FieldsByType.TryGetValue(documentType.Trim(), out var typeFields) ||
                !typeFields.TryGetValue(trimmedField, out fieldType))
            {
                return false;
            }

            canonicalFieldName = typeFields.Keys.First(k => string.Equals(k, trimmedField, StringComparison.OrdinalIgnoreCase));
            return true;
        }

        foreach (var typeFields in FieldsByType.Values)
        {
            if (typeFields.TryGetValue(trimmedField, out fieldType))
            {
                canonicalFieldName = typeFields.Keys.First(k => string.Equals(k, trimmedField, StringComparison.OrdinalIgnoreCase));
                return true;
            }
        }

        return false;
    }

    public static bool IsOperatorAllowed(MetadataFieldType fieldType, MetadataFilterOperator op) =>
        fieldType switch
        {
            MetadataFieldType.Date => op is MetadataFilterOperator.Eq or MetadataFilterOperator.Lt or MetadataFilterOperator.Lte or MetadataFilterOperator.Gt or MetadataFilterOperator.Gte or MetadataFilterOperator.WithinDays,
            MetadataFieldType.Number => op is MetadataFilterOperator.Eq or MetadataFilterOperator.Lt or MetadataFilterOperator.Lte or MetadataFilterOperator.Gt or MetadataFilterOperator.Gte,
            _ => op is MetadataFilterOperator.Eq or MetadataFilterOperator.Contains
        };
}

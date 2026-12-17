using System.Globalization;

namespace Hemou.Domain.Retrieval;

public sealed record MetadataFilterPredicate(
    string FieldName,
    MetadataFieldType FieldType,
    MetadataFilterOperator Operator,
    string Value)
{
    public static MetadataFilterPredicate Create(
        string? documentType,
        string fieldName,
        MetadataFilterOperator op,
        string value)
    {
        if (!MetadataQueryAllowList.IsAllowedDocumentType(documentType))
            throw new ArgumentException($"Document type '{documentType}' is not allow-listed for structured queries.", nameof(documentType));

        if (!MetadataQueryAllowList.TryResolveField(documentType, fieldName, out var canonicalField, out var fieldType))
            throw new ArgumentException($"Field '{fieldName}' is not allow-listed for document type '{documentType ?? "*"}'.", nameof(fieldName));

        if (!MetadataQueryAllowList.IsOperatorAllowed(fieldType, op))
            throw new ArgumentException($"Operator '{op}' is not allowed for field '{canonicalField}' of type '{fieldType}'.", nameof(op));

        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Predicate value cannot be empty.", nameof(value));

        var trimmedValue = value.Trim();

        if (op == MetadataFilterOperator.WithinDays)
        {
            if (!int.TryParse(trimmedValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) || days < 0 || days > 3650)
                throw new ArgumentException("WithinDays value must be an integer between 0 and 3650.", nameof(value));
        }
        else if (fieldType == MetadataFieldType.Date)
        {
            if (!DateOnly.TryParseExact(trimmedValue, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new ArgumentException($"Date field '{canonicalField}' requires yyyy-MM-dd format.", nameof(value));
        }
        else if (fieldType == MetadataFieldType.Number)
        {
            if (!decimal.TryParse(trimmedValue, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
                throw new ArgumentException($"Numeric field '{canonicalField}' requires a valid number.", nameof(value));
        }

        return new MetadataFilterPredicate(canonicalField, fieldType, op, trimmedValue);
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;
using Hemou.Application.Workflow;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class JsonSchemaToolArgumentValidator : IToolArgumentValidator
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    private static readonly HashSet<string> SupportedKeywords = new(StringComparer.Ordinal)
    {
        "type",
        "required",
        "properties",
        "additionalProperties",
        "minLength",
        "maxLength",
        "minimum",
        "maximum",
        "enum",
        "pattern",
        "items",
        "description",
        "title",
        "$schema"
    };

    public void ValidateSchema(string schemaJson)
    {
        if (string.IsNullOrWhiteSpace(schemaJson))
            throw new InvalidOperationException("Tool schema JSON cannot be empty.");

        using var doc = JsonDocument.Parse(schemaJson);
        ValidateSchemaElement(doc.RootElement, "$");
    }

    public Result Validate(string schemaJson, string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
            return Fail("Tool arguments JSON cannot be empty.");

        JsonDocument schemaDoc;
        try
        {
            schemaDoc = JsonDocument.Parse(schemaJson);
        }
        catch (JsonException)
        {
            return Fail("Tool schema JSON is invalid.");
        }

        JsonDocument argsDoc;
        try
        {
            argsDoc = JsonDocument.Parse(argumentsJson);
        }
        catch (JsonException)
        {
            schemaDoc.Dispose();
            return Fail("Tool arguments must be valid JSON.");
        }

        using (schemaDoc)
        using (argsDoc)
        {
            try
            {
                ValidateSchemaElement(schemaDoc.RootElement, "$");
            }
            catch (InvalidOperationException ex)
            {
                return Fail(ex.Message);
            }

            var error = ValidateInstance(schemaDoc.RootElement, argsDoc.RootElement, "$");
            return error is null ? Result.Success() : Fail(error);
        }
    }

    private static void ValidateSchemaElement(JsonElement schema, string path)
    {
        if (schema.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException($"Schema at '{path}' must be a JSON object.");

        foreach (var prop in schema.EnumerateObject())
        {
            if (!SupportedKeywords.Contains(prop.Name))
                throw new InvalidOperationException($"Unsupported JSON schema keyword '{prop.Name}' at '{path}'.");
        }

        if (schema.TryGetProperty("properties", out var propsEl))
        {
            if (propsEl.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"'properties' at '{path}' must be an object.");

            foreach (var p in propsEl.EnumerateObject())
                ValidateSchemaElement(p.Value, $"{path}.properties.{p.Name}");
        }

        if (schema.TryGetProperty("items", out var itemsEl))
            ValidateSchemaElement(itemsEl, $"{path}.items");

        if (schema.TryGetProperty("pattern", out var patternEl))
        {
            if (patternEl.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(patternEl.GetString()))
                throw new InvalidOperationException($"'pattern' at '{path}' must be a non-empty string.");

            _ = new Regex(patternEl.GetString()!, RegexOptions.CultureInvariant, RegexTimeout);
        }
    }

    private static string? ValidateInstance(JsonElement schema, JsonElement instance, string path)
    {
        if (schema.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String)
        {
            var expectedType = typeEl.GetString();
            if (!MatchesType(instance, expectedType))
                return $"Value at '{path}' must be of type '{expectedType}'.";
        }

        if (schema.TryGetProperty("enum", out var enumEl) && enumEl.ValueKind == JsonValueKind.Array)
        {
            var matched = enumEl.EnumerateArray().Any(allowed => JsonElementEquals(allowed, instance));
            if (!matched)
                return $"Value at '{path}' is not in the allowed enum set.";
        }

        if (instance.ValueKind == JsonValueKind.String)
        {
            var str = instance.GetString() ?? string.Empty;
            if (schema.TryGetProperty("minLength", out var minLenEl) && str.Length < minLenEl.GetInt32())
                return $"String at '{path}' is shorter than minLength {minLenEl.GetInt32()}.";
            if (schema.TryGetProperty("maxLength", out var maxLenEl) && str.Length > maxLenEl.GetInt32())
                return $"String at '{path}' exceeds maxLength {maxLenEl.GetInt32()}.";
            if (schema.TryGetProperty("pattern", out var patEl) && patEl.ValueKind == JsonValueKind.String)
            {
                try
                {
                    if (!Regex.IsMatch(str, patEl.GetString()!, RegexOptions.CultureInvariant, RegexTimeout))
                        return $"String at '{path}' does not match required pattern.";
                }
                catch (RegexMatchTimeoutException)
                {
                    return $"Pattern evaluation timed out at '{path}'.";
                }
            }
        }

        if (instance.ValueKind == JsonValueKind.Number)
        {
            var num = instance.GetDouble();
            if (schema.TryGetProperty("minimum", out var minEl) && num < minEl.GetDouble())
                return $"Number at '{path}' is less than minimum {minEl.GetDouble()}.";
            if (schema.TryGetProperty("maximum", out var maxEl) && num > maxEl.GetDouble())
                return $"Number at '{path}' exceeds maximum {maxEl.GetDouble()}.";
        }

        if (instance.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var itemsSchema))
        {
            var index = 0;
            foreach (var item in instance.EnumerateArray())
            {
                var itemErr = ValidateInstance(itemsSchema, item, $"{path}[{index}]");
                if (itemErr is not null)
                    return itemErr;
                index++;
            }
        }

        if (instance.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var reqEl) && reqEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var reqProp in reqEl.EnumerateArray())
                {
                    var name = reqProp.GetString();
                    if (!string.IsNullOrEmpty(name) && !instance.TryGetProperty(name, out _))
                        return $"Missing required property '{name}' at '{path}'.";
                }
            }

            var hasProps = schema.TryGetProperty("properties", out var propsSchema) &&
                           propsSchema.ValueKind == JsonValueKind.Object;
            var allowAdditional = !schema.TryGetProperty("additionalProperties", out var addEl) ||
                                  addEl.ValueKind != JsonValueKind.False;

            foreach (var prop in instance.EnumerateObject())
            {
                if (hasProps && propsSchema.TryGetProperty(prop.Name, out var propSchema))
                {
                    var propErr = ValidateInstance(propSchema, prop.Value, $"{path}.{prop.Name}");
                    if (propErr is not null)
                        return propErr;
                }
                else if (!allowAdditional)
                {
                    return $"Additional property '{prop.Name}' is not allowed at '{path}'.";
                }
            }
        }

        return null;
    }

    private static bool MatchesType(JsonElement instance, string? expectedType) => expectedType switch
    {
        "object" => instance.ValueKind == JsonValueKind.Object,
        "array" => instance.ValueKind == JsonValueKind.Array,
        "string" => instance.ValueKind == JsonValueKind.String,
        "boolean" => instance.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => instance.ValueKind == JsonValueKind.Null,
        "number" => instance.ValueKind == JsonValueKind.Number,
        "integer" => instance.ValueKind == JsonValueKind.Number && instance.TryGetInt64(out _),
        _ => false
    };

    private static bool JsonElementEquals(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind)
            return false;

        return a.ValueKind switch
        {
            JsonValueKind.String => string.Equals(a.GetString(), b.GetString(), StringComparison.Ordinal),
            JsonValueKind.Number => a.GetDecimal() == b.GetDecimal(),
            JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null => true,
            _ => string.Equals(a.GetRawText(), b.GetRawText(), StringComparison.Ordinal)
        };
    }

    private static Result Fail(string message) =>
        Result.Failure(new DomainError("workflow.invalid_arguments", message));
}

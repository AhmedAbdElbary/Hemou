using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Hemou.Application.Audit.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Audit;

public sealed class RegexAndFieldPiiRedactor : IPiiRedactor
{
    private const string RedactedMarker = "[REDACTED]";
    private static readonly string[] DefaultPiiFields =
    [
        "drawn_by",
        "checked_by",
        "approved_by",
        "inspector_name"
    ];

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    private readonly bool _enabled;
    private readonly HashSet<string> _piiFields;
    private readonly Regex[] _regexes;

    public RegexAndFieldPiiRedactor(
        IOptions<AuditOptions> options,
        IConfiguration? configuration = null)
    {
        var opts = options.Value;
        _enabled = opts.EnablePiiRedaction;

        _piiFields = new HashSet<string>(DefaultPiiFields, StringComparer.OrdinalIgnoreCase);
        if (configuration is not null)
        {
            var docTypesSection = configuration.GetSection("Hemou:DocumentIntelligence:Types");
            foreach (var docType in docTypesSection.GetChildren())
            {
                foreach (var field in docType.GetSection("FieldSchemas").GetChildren())
                {
                    var isPersonalData = field.GetValue<bool>("IsPersonalData");
                    var name = field.GetValue<string>("Name");
                    if (isPersonalData && !string.IsNullOrWhiteSpace(name))
                        _piiFields.Add(name.Trim());
                }
            }
        }

        _regexes = opts.PiiPatterns
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => new Regex(p, RegexOptions.Compiled | RegexOptions.CultureInvariant, RegexTimeout))
            .ToArray();
    }

    public string RedactText(string input)
    {
        if (string.IsNullOrEmpty(input) || !_enabled || _regexes.Length == 0)
            return input;

        var result = input;
        foreach (var regex in _regexes)
            result = regex.Replace(result, RedactedMarker);

        return result;
    }

    public string RedactJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || !_enabled)
            return json;

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return RedactText(json);
        }

        if (root is null)
            return json;

        var redacted = RedactNode(root);
        return redacted.ToJsonString();
    }

    private JsonNode RedactNode(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var prop in obj.ToList())
                {
                    if (prop.Value is null)
                        continue;

                    if (_piiFields.Contains(prop.Key))
                    {
                        if (prop.Value is JsonArray piiArr)
                        {
                            for (var i = 0; i < piiArr.Count; i++)
                                piiArr[i] = JsonValue.Create(RedactedMarker);
                        }
                        else
                        {
                            obj[prop.Key] = JsonValue.Create(RedactedMarker);
                        }
                    }
                    else
                    {
                        var redactedChild = RedactNode(prop.Value);
                        if (!ReferenceEquals(redactedChild, prop.Value))
                            obj[prop.Key] = redactedChild;
                    }
                }
                return obj;

            case JsonArray arr:
                for (var i = 0; i < arr.Count; i++)
                {
                    var item = arr[i];
                    if (item is null)
                        continue;

                    var redactedItem = RedactNode(item);
                    if (!ReferenceEquals(redactedItem, item))
                        arr[i] = redactedItem;
                }
                return arr;

            case JsonValue val when val.TryGetValue<string>(out var str):
                var scrubbed = RedactText(str);
                return string.Equals(scrubbed, str, StringComparison.Ordinal)
                    ? val
                    : JsonValue.Create(scrubbed)!;

            default:
                return node;
        }
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hemou.Domain.Workflow;

public sealed partial record SerializedAgentState
{
    private static readonly HashSet<string> DeniedPropertyNames = new(StringComparer.Ordinal)
    {
        "accesstoken",
        "refreshtoken",
        "idtoken",
        "token",
        "authorization",
        "bearer",
        "clientsecret"
    };

    public static readonly SerializedAgentState Empty = new("{}");

    public SerializedAgentState(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("Serialized agent state cannot be empty.", nameof(json));

        using var doc = JsonDocument.Parse(json);
        InspectElement(doc.RootElement);
        Json = json;
    }

    public string Json { get; }

    private static void InspectElement(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    var normalized = NormalizePropertyName(prop.Name);
                    if (DeniedPropertyNames.Contains(normalized))
                        throw new InvalidOperationException($"Serialized agent state must never contain property '{prop.Name}'.");

                    InspectElement(prop.Value);
                }
                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    InspectElement(item);
                break;

            case JsonValueKind.String:
                var val = element.GetString();
                if (!string.IsNullOrEmpty(val) &&
                    (val.Contains("bearer ", StringComparison.OrdinalIgnoreCase) || JwtPattern().IsMatch(val)))
                {
                    throw new InvalidOperationException("Serialized agent state must never contain bearer or refresh tokens.");
                }
                break;
        }
    }

    private static string NormalizePropertyName(string name)
    {
        Span<char> buffer = stackalloc char[name.Length];
        var idx = 0;
        foreach (var ch in name)
        {
            if (ch is '_' or '-')
                continue;
            buffer[idx++] = char.ToLowerInvariant(ch);
        }

        return new string(buffer[..idx]);
    }

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex JwtPattern();
}

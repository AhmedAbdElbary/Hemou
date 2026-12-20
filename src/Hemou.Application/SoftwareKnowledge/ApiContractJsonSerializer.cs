using System.Text.Json;
using System.Text.Json.Nodes;
using Hemou.Domain.SoftwareKnowledge;

namespace Hemou.Application.SoftwareKnowledge;

/// <summary>
/// Stable JSON shapes for effective auth requirements and security scheme definitions, shared by persistence and
/// integration events. Unknown auth is always serialized as <c>{"kind":"unknown"}</c>, never as anonymous.
/// </summary>
public static class ApiContractJsonSerializer
{
    public static string SerializeAuth(EffectiveAuthRequirement auth)
    {
        ArgumentNullException.ThrowIfNull(auth);
        var root = new JsonObject { ["kind"] = KindName(auth.Kind) };
        if (auth.Kind == AuthRequirementKind.Requirements)
        {
            var alternatives = new JsonArray();
            foreach (var alternative in auth.Alternatives)
            {
                var andSet = new JsonArray();
                foreach (var scheme in alternative.Schemes)
                {
                    andSet.Add(new JsonObject
                    {
                        ["scheme"] = scheme.SchemeName,
                        ["scopes"] = new JsonArray(scheme.Scopes.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray())
                    });
                }

                alternatives.Add(andSet);
            }

            root["alternatives"] = alternatives;
        }

        return root.ToJsonString();
    }

    public static EffectiveAuthRequirement DeserializeAuth(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return EffectiveAuthRequirement.Unknown;

        var root = JsonNode.Parse(json) as JsonObject;
        var kind = root?["kind"]?.GetValue<string>();
        switch (kind)
        {
            case "anonymous":
                return EffectiveAuthRequirement.Anonymous;
            case "requirements":
                var alternatives = (root!["alternatives"] as JsonArray ?? [])
                    .Select(alt => new AuthRequirementAlternative((alt as JsonArray ?? [])
                        .OfType<JsonObject>()
                        .Select(s => new AuthSchemeRequirement(
                            s["scheme"]!.GetValue<string>(),
                            (s["scopes"] as JsonArray ?? []).Select(x => x!.GetValue<string>())))))
                    .ToArray();
                return EffectiveAuthRequirement.FromDeclared(alternatives);
            default:
                return EffectiveAuthRequirement.Unknown;
        }
    }

    public static string SerializeSecuritySchemes(IReadOnlyList<SecuritySchemeDefinition> schemes)
    {
        ArgumentNullException.ThrowIfNull(schemes);
        var array = new JsonArray();
        foreach (var scheme in schemes)
        {
            array.Add(new JsonObject
            {
                ["name"] = scheme.Name,
                ["type"] = scheme.Type.ToString(),
                ["rawType"] = scheme.RawType,
                ["in"] = scheme.Location,
                ["parameterName"] = scheme.ParameterName,
                ["scheme"] = scheme.Scheme,
                ["bearerFormat"] = scheme.BearerFormat,
                ["openIdConnectUrl"] = scheme.OpenIdConnectUrl,
                ["scopes"] = new JsonArray(scheme.Scopes.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray())
            });
        }

        return array.ToJsonString();
    }

    public static IReadOnlyList<SecuritySchemeDefinition> DeserializeSecuritySchemes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        return (JsonNode.Parse(json) as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(s => new SecuritySchemeDefinition(
                s["name"]!.GetValue<string>(),
                Enum.Parse<SecuritySchemeType>(s["type"]!.GetValue<string>()),
                s["rawType"]?.GetValue<string>() ?? string.Empty,
                s["in"]?.GetValue<string>(),
                s["parameterName"]?.GetValue<string>(),
                s["scheme"]?.GetValue<string>(),
                s["bearerFormat"]?.GetValue<string>(),
                s["openIdConnectUrl"]?.GetValue<string>(),
                (s["scopes"] as JsonArray ?? []).Select(x => x!.GetValue<string>()).ToArray()))
            .ToArray();
    }

    private static string KindName(AuthRequirementKind kind) => kind switch
    {
        AuthRequirementKind.Anonymous => "anonymous",
        AuthRequirementKind.Requirements => "requirements",
        _ => "unknown"
    };
}
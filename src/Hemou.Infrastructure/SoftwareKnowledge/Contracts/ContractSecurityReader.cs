using System.Text.Json.Nodes;
using Hemou.Domain.SoftwareKnowledge;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>Maps OpenAPI/AsyncAPI security scheme and security requirement JSON to domain value objects.</summary>
public static class ContractSecurityReader
{
    /// <summary>
    /// Reads an OpenAPI/AsyncAPI 2.x security requirement list (<c>[{scheme: [scopes]}, ...]</c>).
    /// Returns <c>null</c> when <paramref name="node"/> is absent (not declared).
    /// </summary>
    public static IReadOnlyList<AuthRequirementAlternative>? ReadRequirementList(JsonNode? node, bool declared)
    {
        if (!declared)
            return null;

        if (node is not JsonArray array)
            throw new InvalidDataException("A security requirement list must be an array.");

        var alternatives = new List<AuthRequirementAlternative>();
        foreach (var item in array)
        {
            if (item is not JsonObject requirement)
                throw new InvalidDataException("A security requirement must be an object.");

            alternatives.Add(new AuthRequirementAlternative(
                requirement.Select(p => new AuthSchemeRequirement(p.Key, ReadStrings(p.Value)))));
        }

        return alternatives;
    }

    public static IReadOnlyList<SecuritySchemeDefinition> ReadSchemes(JsonObject? schemes)
    {
        if (schemes is null)
            return [];

        var definitions = new List<SecuritySchemeDefinition>();
        foreach (var (name, value) in schemes.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (value is JsonObject scheme)
                definitions.Add(ReadScheme(name, scheme));
        }

        return definitions;
    }

    public static SecuritySchemeDefinition ReadScheme(string name, JsonObject scheme)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        var rawType = GetString(scheme, "type") ?? "unknown";
        var httpScheme = GetString(scheme, "scheme");
        return new SecuritySchemeDefinition(
            name,
            MapType(rawType, httpScheme),
            rawType,
            location: GetString(scheme, "in"),
            parameterName: GetString(scheme, "name"),
            scheme: httpScheme,
            bearerFormat: GetString(scheme, "bearerFormat"),
            openIdConnectUrl: GetString(scheme, "openIdConnectUrl"),
            scopes: ReadFlowScopes(scheme["flows"] as JsonObject));
    }

    public static SecuritySchemeType MapType(string rawType, string? httpScheme) =>
        rawType.ToLowerInvariant() switch
        {
            "apikey" or "httpapikey" => SecuritySchemeType.ApiKey,
            "http" => httpScheme?.ToLowerInvariant() switch
            {
                "basic" => SecuritySchemeType.HttpBasic,
                "bearer" => SecuritySchemeType.HttpBearer,
                _ => SecuritySchemeType.HttpOther
            },
            "oauth2" => SecuritySchemeType.OAuth2,
            "openidconnect" => SecuritySchemeType.OpenIdConnect,
            "mutualtls" or "x509" => SecuritySchemeType.MutualTls,
            "userpassword" or "plain" => SecuritySchemeType.UserPassword,
            "scramsha256" or "scramsha512" or "gssapi" => SecuritySchemeType.Sasl,
            "symmetricencryption" or "asymmetricencryption" => SecuritySchemeType.Encryption,
            _ => SecuritySchemeType.Other
        };

    public static string? GetString(JsonObject? obj, string property) =>
        obj is not null && obj.TryGetPropertyValue(property, out var node) && node is JsonValue value &&
        value.TryGetValue<string>(out var text)
            ? text
            : null;

    public static IReadOnlyList<string> ReadStrings(JsonNode? node) =>
        node is JsonArray array
            ? array.OfType<JsonValue>()
                .Select(v => v.TryGetValue<string>(out var s) ? s : null)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!)
                .ToArray()
            : [];

    private static IReadOnlyList<string> ReadFlowScopes(JsonObject? flows)
    {
        if (flows is null)
            return [];

        var scopes = new List<string>();
        foreach (var (_, flow) in flows)
        {
            if (flow is not JsonObject flowObject)
                continue;

            var scopeMap = (flowObject["scopes"] ?? flowObject["availableScopes"]) as JsonObject;
            if (scopeMap is not null)
                scopes.AddRange(scopeMap.Select(p => p.Key));
        }

        return scopes;
    }
}

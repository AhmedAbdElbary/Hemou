namespace Hemou.Domain.SoftwareKnowledge;

public sealed record SecuritySchemeDefinition
{
    public SecuritySchemeDefinition(
        string name,
        SecuritySchemeType type,
        string rawType,
        string? location = null,
        string? parameterName = null,
        string? scheme = null,
        string? bearerFormat = null,
        string? openIdConnectUrl = null,
        IReadOnlyList<string>? scopes = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Security scheme name cannot be empty.", nameof(name));

        Name = name.Trim();
        Type = type;
        RawType = string.IsNullOrWhiteSpace(rawType) ? type.ToString() : rawType.Trim();
        Location = location;
        ParameterName = parameterName;
        Scheme = scheme;
        BearerFormat = bearerFormat;
        OpenIdConnectUrl = openIdConnectUrl;
        Scopes = (scopes ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    public string Name { get; }
    public SecuritySchemeType Type { get; }
    public string RawType { get; }
    public string? Location { get; }
    public string? ParameterName { get; }
    public string? Scheme { get; }
    public string? BearerFormat { get; }
    public string? OpenIdConnectUrl { get; }
    public IReadOnlyList<string> Scopes { get; }
}
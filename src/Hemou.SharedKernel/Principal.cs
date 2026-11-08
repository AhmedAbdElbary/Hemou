namespace Hemou.SharedKernel;

public sealed record Principal
{
    public Principal(PrincipalKind kind, string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            throw new ArgumentException("Principal identifier cannot be empty.", nameof(identifier));

        Kind = kind;
        Identifier = identifier.Trim();
    }

    public PrincipalKind Kind { get; }
    public string Identifier { get; }

    public static Principal Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Principal value cannot be empty.", nameof(value));

        var trimmed = value.Trim();
        var colonIndex = trimmed.IndexOf(':');
        if (colonIndex <= 0 || colonIndex == trimmed.Length - 1)
            return new Principal(PrincipalKind.Role, trimmed);

        var kindPart = trimmed[..colonIndex];
        var idPart = trimmed[(colonIndex + 1)..];
        if (!Enum.TryParse<PrincipalKind>(kindPart, ignoreCase: true, out var kind))
            return new Principal(PrincipalKind.Role, trimmed);

        return new Principal(kind, idPart);
    }

    public override string ToString() => $"{Kind.ToString().ToLowerInvariant()}:{Identifier}";
}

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

    public override string ToString() => $"{Kind.ToString().ToLowerInvariant()}:{Identifier}";
}

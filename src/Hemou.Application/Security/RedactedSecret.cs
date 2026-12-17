namespace Hemou.Application.Security;

public sealed class RedactedSecret
{
    private readonly string _value;

    public RedactedSecret(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        _value = value;
    }

    public string Reveal() => _value;

    public override string ToString() => "***";
}

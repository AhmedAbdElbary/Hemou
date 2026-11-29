namespace Hemou.Domain.SoftwareKnowledge;

public sealed record RemoteUrl
{
    private RemoteUrl(string value) => Value = value;

    public string Value { get; }

    public static RemoteUrl Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("RemoteUrl cannot be empty.", nameof(value));

        var trimmed = value.Trim();

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            throw new ArgumentException("RemoteUrl must be a valid absolute URI.", nameof(value));

        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("RemoteUrl must not contain embedded credentials or userinfo.", nameof(value));

        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme is not ("https" or "http" or "file"))
            throw new ArgumentException($"Unsupported RemoteUrl scheme '{uri.Scheme}'. Only https, http, or file are allowed.", nameof(value));

        return new RemoteUrl(trimmed);
    }

    public override string ToString() => Value;
}

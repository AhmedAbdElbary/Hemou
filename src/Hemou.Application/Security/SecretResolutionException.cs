namespace Hemou.Application.Security;

public sealed class SecretResolutionException : Exception
{
    public SecretResolutionException(string scheme, string referenceName, string reason, Exception? innerException = null)
        : base($"Failed to resolve secret '{scheme}:{referenceName}': {reason}", innerException)
    {
        Scheme = scheme;
        ReferenceName = referenceName;
    }

    public SecretResolutionException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Scheme = string.Empty;
        ReferenceName = string.Empty;
    }

    public string Scheme { get; }
    public string ReferenceName { get; }
}

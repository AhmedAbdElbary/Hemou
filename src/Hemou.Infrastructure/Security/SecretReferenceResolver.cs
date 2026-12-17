using System.Text.RegularExpressions;
using Hemou.Application.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Security;

public sealed partial class SecretReferenceResolver(
    IOptions<SecretOptions> options,
    IConfiguration? configuration = null) : ISecretResolver
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    public RedactedSecret Resolve(string secretRef)
    {
        var (scheme, name) = ParseReference(secretRef);
        return scheme switch
        {
            "env" => ResolveEnv(name),
            "file" => ResolveFile(name),
            _ => throw new SecretResolutionException(scheme, name, "Unsupported secret scheme.")
        };
    }

    public bool IsConfigured(string? secretRef)
    {
        if (string.IsNullOrWhiteSpace(secretRef))
            return false;

        try
        {
            _ = Resolve(secretRef);
            return true;
        }
        catch (SecretResolutionException)
        {
            return false;
        }
    }

    private static (string Scheme, string Name) ParseReference(string secretRef)
    {
        if (string.IsNullOrWhiteSpace(secretRef))
            throw new SecretResolutionException("unknown", string.Empty, "Secret reference is empty.");

        var colonIndex = secretRef.IndexOf(':');
        if (colonIndex <= 0 || colonIndex == secretRef.Length - 1)
            throw new SecretResolutionException("unknown", "<invalid>", "Secret reference must use 'env:NAME' or 'file:NAME' format.");

        var scheme = secretRef[..colonIndex];
        var name = secretRef[(colonIndex + 1)..];

        if (scheme is not ("env" or "file"))
            throw new SecretResolutionException(scheme, name, "Unsupported secret scheme; only 'env:' and 'file:' are supported.");

        if (!ValidRefNameRegex().IsMatch(name) || name.Contains("..", StringComparison.Ordinal))
            throw new SecretResolutionException(scheme, name, "Secret reference name contains invalid characters or path traversal.");

        return (scheme, name);
    }

    private RedactedSecret ResolveEnv(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrEmpty(value))
            value = configuration?[name];

        if (string.IsNullOrEmpty(value))
            throw new SecretResolutionException("env", name, "Environment variable is not set or empty.");

        return new RedactedSecret(value);
    }

    private RedactedSecret ResolveFile(string name)
    {
        if (Path.IsPathRooted(name) || name.Contains('\\') || name.StartsWith('/'))
            throw new SecretResolutionException("file", name, "Secret file reference must be a relative path within the secrets directory.");

        var configuredDir = string.IsNullOrWhiteSpace(options.Value.Directory) ? "/run/secrets" : options.Value.Directory;
        var baseDir = Path.GetFullPath(configuredDir);
        var baseDirWithSep = baseDir.EndsWith(Path.DirectorySeparatorChar)
            ? baseDir
            : baseDir + Path.DirectorySeparatorChar;

        var relativeNative = name.Replace('/', Path.DirectorySeparatorChar);
        var candidatePath = Path.GetFullPath(Path.Combine(baseDir, relativeNative));

        if (!candidatePath.StartsWith(baseDirWithSep, PathComparison))
            throw new SecretResolutionException("file", name, "Secret file path escapes the configured secrets directory.");

        if (!File.Exists(candidatePath))
            throw new SecretResolutionException("file", name, "Secret file does not exist.");

        var fileInfo = new FileInfo(candidatePath);
        if (fileInfo.LinkTarget is not null || fileInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            var resolved = fileInfo.ResolveLinkTarget(returnFinalTarget: true);
            if (resolved is null || !Path.GetFullPath(resolved.FullName).StartsWith(baseDirWithSep, PathComparison))
                throw new SecretResolutionException("file", name, "Secret file symlink target escapes the configured secrets directory.");
        }

        string content;
        try
        {
            content = File.ReadAllText(candidatePath).TrimEnd('\r', '\n');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SecretResolutionException("file", name, "Secret file could not be read.", ex);
        }

        if (string.IsNullOrEmpty(content))
            throw new SecretResolutionException("file", name, "Secret file is empty.");

        return new RedactedSecret(content);
    }

    [GeneratedRegex("^[A-Za-z0-9_.\\-/]{1,120}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidRefNameRegex();
}

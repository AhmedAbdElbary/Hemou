using System.Net;
using Hemou.Application.SoftwareKnowledge.Graph;
using Hemou.Domain.SoftwareKnowledge.Graph;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

/// <summary>
/// Resolves names to <c>service:{org}/{app}</c> keys. A configured alias wins; otherwise the lowercased name is the
/// application name. Identity is never guessed beyond exact names, aliases and the first DNS label of a host.
/// </summary>
public sealed class ServiceIdentityResolver(IOptions<ServiceGraphOptions> options) : IServiceIdentityResolver
{
    private readonly ServiceGraphOptions _options = options.Value;

    public CanonicalNodeKey ResolveService(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Service name is required.", nameof(name));

        var trimmed = name.Trim();
        var application = _options.ServiceAliases.TryGetValue(trimmed, out var alias) ? alias : trimmed;
        return CanonicalNodeKey.Service(_options.Organization, application);
    }

    public CanonicalNodeKey? ResolveHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return null;

        var trimmed = host.Trim().Trim('[', ']');
        if (trimmed.IndexOfAny(['{', '}', '$', '<', '>', ' ', '%']) >= 0 ||
            IPAddress.TryParse(trimmed, out _) ||
            trimmed.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (_options.ServiceAliases.TryGetValue(trimmed, out var aliasForHost))
            return CanonicalNodeKey.Service(_options.Organization, aliasForHost);

        var label = trimmed.Split('.')[0];
        if (label.Length == 0 || !label.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return null;

        return ResolveService(label);
    }
}
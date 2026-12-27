using System.Net;

namespace Hemou.Infrastructure.Security;

/// <summary>
/// Decides whether a globally configured AI/OCR endpoint is a verified local destination.
/// Only loopback addresses, <c>localhost</c>, or hosts explicitly listed in
/// <see cref="ExternalAiOptions.TrustedLocalHosts"/> qualify.
/// </summary>
public static class TrustedLocalAiEndpoint
{
    public static bool IsVerifiablyLocalProvider(string? providerKind, string? endpoint, IEnumerable<string>? trustedLocalHosts) =>
        (string.Equals(providerKind, "Ollama", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(providerKind, "TesseractHttp", StringComparison.OrdinalIgnoreCase)) &&
        IsTrusted(endpoint, trustedLocalHosts);

    public static bool IsTrusted(string? endpoint, IEnumerable<string>? trustedLocalHosts)
    {
        if (string.IsNullOrWhiteSpace(endpoint) ||
            !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        var isHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        if (!isHttp || !string.IsNullOrEmpty(uri.UserInfo))
            return false;

        var host = uri.DnsSafeHost;
        if (string.IsNullOrWhiteSpace(host))
            return false;

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            return true;

        if (IPAddress.TryParse(host, out var address))
            return IPAddress.IsLoopback(address);

        return trustedLocalHosts?.Any(h =>
            !string.IsNullOrWhiteSpace(h) &&
            string.Equals(h.Trim(), host, StringComparison.OrdinalIgnoreCase)) == true;
    }
}

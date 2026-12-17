using System.Net;
using System.Net.Sockets;
using Hemou.Application.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Security;

public sealed class ExternalEndpointValidator(
    IOptions<ExternalAiOptions> options,
    IHostEnvironment? environment = null) : IExternalEndpointValidator
{
    public bool TryValidate(string endpoint, out Uri? validatedUri, out string? errorMessage)
    {
        validatedUri = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(endpoint) || !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri))
        {
            errorMessage = "Endpoint must be an absolute URI.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            errorMessage = "Endpoint URI must not contain userinfo credentials.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Fragment))
        {
            errorMessage = "Endpoint URI must not contain a fragment.";
            return false;
        }

        var isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var isHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        if (!isHttps && !isHttp)
        {
            errorMessage = "Endpoint URI must use https:// (or http:// only for loopback in Development when explicitly enabled).";
            return false;
        }

        var allowLoopback = IsLoopbackOptInActive();
        if (!isHttps && !(allowLoopback && IsLoopbackHostNameOrIp(uri.DnsSafeHost)))
        {
            errorMessage = "External AI endpoints must use https://.";
            return false;
        }

        var host = uri.DnsSafeHost;
        if (string.IsNullOrWhiteSpace(host))
        {
            errorMessage = "Endpoint URI must specify a valid host.";
            return false;
        }

        var allowedHosts = options.Value.AllowedHosts;
        if (allowedHosts is { Length: > 0 } &&
            !allowedHosts.Any(h => string.Equals(h, host, StringComparison.OrdinalIgnoreCase)))
        {
            errorMessage = $"Endpoint host '{host}' is not in Hemou:ExternalAi:AllowedHosts.";
            return false;
        }

        if (IPAddress.TryParse(host, out var ip))
        {
            if (IsIpAddressBlocked(ip))
            {
                errorMessage = $"Endpoint IP address '{ip}' is in a blocked or private network range.";
                return false;
            }
        }
        else if (!allowLoopback && IsLocalHostname(host))
        {
            errorMessage = $"Endpoint host '{host}' is a local-only hostname.";
            return false;
        }

        validatedUri = uri;
        return true;
    }

    public bool IsIpAddressBlocked(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        var normalized = NormalizeIpAddress(address);
        if (IsLoopbackOptInActive() && IPAddress.IsLoopback(normalized))
            return false;

        if (normalized.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = normalized.GetAddressBytes();
            if (b[0] == 0) return true; // 0.0.0.0/8
            if (b[0] == 10) return true; // 10.0.0.0/8
            if (b[0] == 100 && (b[1] & 0xC0) == 64) return true; // 100.64.0.0/10 (CGNAT)
            if (b[0] == 127) return true; // 127.0.0.0/8
            if (b[0] == 169 && b[1] == 254) return true; // 169.254.0.0/16 (link-local / metadata)
            if (b[0] == 172 && (b[1] & 0xF0) == 16) return true; // 172.16.0.0/12
            if (b[0] == 192 && b[1] == 168) return true; // 192.168.0.0/16
            if ((b[0] & 0xF0) == 224) return true; // 224.0.0.0/4 (multicast)
            if ((b[0] & 0xF0) == 240) return true; // 240.0.0.0/4 (reserved + 255.255.255.255)
            return false;
        }

        if (normalized.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (normalized.Equals(IPAddress.IPv6Any) ||
                normalized.Equals(IPAddress.IPv6None) ||
                normalized.Equals(IPAddress.IPv6Loopback))
            {
                return true;
            }

            var b = normalized.GetAddressBytes();
            if ((b[0] & 0xFE) == 0xFC) return true; // fc00::/7 (ULA)
            if (b[0] == 0xFE && (b[1] & 0xC0) == 0x80) return true; // fe80::/10 (link-local)
            if (b[0] == 0xFF) return true; // ff00::/8 (multicast)
            return false;
        }

        return true;
    }

    public static string SanitizeUri(Uri? uri)
    {
        if (uri is null)
            return "<null>";

        return $"{uri.Scheme}://{uri.Authority}{uri.AbsolutePath}";
    }

    private bool IsLoopbackOptInActive() =>
        environment is not null &&
        environment.IsDevelopment() &&
        options.Value.AllowInsecureLoopbackForDevelopment;

    private static bool IsLoopbackHostNameOrIp(string host)
    {
        if (IPAddress.TryParse(host, out var ip))
            return IPAddress.IsLoopback(NormalizeIpAddress(ip));

        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLocalHostname(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);

    private static IPAddress NormalizeIpAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            return address.MapToIPv4();

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            var isIpv4Compatible = true;
            for (var i = 0; i < 12; i++)
            {
                if (bytes[i] != 0)
                {
                    isIpv4Compatible = false;
                    break;
                }
            }

            if (isIpv4Compatible && (bytes[12] != 0 || bytes[13] != 0 || bytes[14] != 0 || bytes[15] > 1))
                return new IPAddress(bytes.AsSpan(12, 4));
        }

        return address;
    }
}

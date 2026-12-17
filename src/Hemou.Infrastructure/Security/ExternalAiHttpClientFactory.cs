using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Security;

public static class ExternalAiHttpClientFactory
{
    public const string ClientName = "HemouExternalAi";

    public static SocketsHttpHandler CreatePrimaryHandler(
        ExternalEndpointValidator validator,
        IOptions<ExternalAiOptions> options,
        Func<string, CancellationToken, Task<IPAddress[]>>? dnsResolver = null)
    {
        var resolveDns = dnsResolver ?? Dns.GetHostAddressesAsync;

        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = options.Value.UseProxy,
            MaxResponseHeadersLength = 64,
            ConnectCallback = async (context, cancellationToken) =>
            {
                var host = context.DnsEndPoint.Host;
                IPAddress[] addresses;
                if (IPAddress.TryParse(host, out var literal))
                {
                    addresses = [literal];
                }
                else
                {
                    addresses = await resolveDns(host, cancellationToken);
                }

                if (addresses.Length == 0)
                    throw new HttpRequestException($"External AI host '{host}' did not resolve to any IP addresses.");

                foreach (var addr in addresses)
                {
                    if (validator.IsIpAddressBlocked(addr))
                    {
                        throw new HttpRequestException(
                            $"External AI host '{host}' resolved to a blocked IP address.");
                    }
                }

                var target = addresses[0];
                var socket = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                {
                    NoDelay = true
                };

                try
                {
                    await socket.ConnectAsync(target, context.DnsEndPoint.Port, cancellationToken);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
    }
}

using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Security;

public sealed class ExternalAiGuardHandler(IOptions<ExternalAiOptions> options) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var sanitizedUri = ExternalEndpointValidator.SanitizeUri(request.RequestUri);
        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new HttpRequestException(
                $"External AI request to '{sanitizedUri}' failed: {ex.StatusCode?.ToString() ?? "network_error"}.",
                null,
                ex.StatusCode);
        }

        var statusCode = (int)response.StatusCode;
        if (statusCode is >= 300 and < 400)
        {
            response.Dispose();
            throw new HttpRequestException(
                $"External AI request to '{sanitizedUri}' received redirect status {statusCode}, which is not allowed.",
                null,
                response.StatusCode);
        }

        var maxBytes = options.Value.MaxResponseBytes;
        if (maxBytes > 0 &&
            response.Content.Headers.ContentLength is { } contentLength &&
            contentLength > maxBytes)
        {
            response.Dispose();
            throw new HttpRequestException(
                $"External AI response from '{sanitizedUri}' exceeded maximum allowed size ({maxBytes} bytes).");
        }

        // Chunked or missing Content-Length responses are bounded on the bytes actually read by any consumer.
        if (maxBytes > 0)
            response.Content = new BoundedHttpContent(response.Content, maxBytes);

        return response;
    }
}

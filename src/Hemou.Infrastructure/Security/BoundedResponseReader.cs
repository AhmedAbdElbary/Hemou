using System.Text;

namespace Hemou.Infrastructure.Security;

/// <summary>
/// Reads AI provider response bodies while enforcing a byte cap on the bytes actually read
/// (chunked or missing Content-Length cannot bypass it).
/// </summary>
public static class BoundedResponseReader
{
    public const int MaxErrorBodyBytes = 64 * 1024;

    public static async Task<string> ReadAsStringAsync(HttpContent content, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        await using var stream = await OpenReadStreamAsync(content, maxBytes, cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<Stream> OpenReadStreamAsync(HttpContent content, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (maxBytes > 0 && content.Headers.ContentLength is { } length && length > maxBytes)
            throw new InvalidOperationException($"External AI response exceeded the maximum allowed size ({maxBytes} bytes).");

        var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return new BoundedReadStream(stream, maxBytes);
    }

    /// <summary>Reads at most <see cref="MaxErrorBodyBytes"/> (or <paramref name="maxResponseBytes"/>, if smaller) of an error body; the remainder is discarded, never buffered.</summary>
    public static async Task<string> ReadErrorPrefixAsync(HttpContent content, long maxResponseBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var buffer = new byte[maxResponseBytes > 0 ? (int)Math.Min(MaxErrorBodyBytes, maxResponseBytes) : MaxErrorBodyBytes];
            var total = 0;
            int read;
            while (total < buffer.Length &&
                   (read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
            }

            return Encoding.UTF8.GetString(buffer, 0, total);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or InvalidOperationException)
        {
            return string.Empty;
        }
    }
}

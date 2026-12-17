using System.Net;

namespace Hemou.Infrastructure.Security;

/// <summary>
/// Wraps external AI response content so every consumer (buffered reads, ResponseHeadersRead streams, OllamaSharp)
/// reads through a <see cref="BoundedReadStream"/> that fails once more than <c>maxBytes</c> are actually read.
/// </summary>
public sealed class BoundedHttpContent : HttpContent
{
    private readonly HttpContent _inner;
    private readonly long _maxBytes;

    public BoundedHttpContent(HttpContent inner, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
        _maxBytes = maxBytes;
        foreach (var header in inner.Headers)
            Headers.TryAddWithoutValidation(header.Key, header.Value);
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        await using var source = await CreateContentReadStreamAsync(cancellationToken).ConfigureAwait(false);
        await source.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    protected override Task<Stream> CreateContentReadStreamAsync() =>
        CreateContentReadStreamAsync(CancellationToken.None);

    protected override async Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
        new BoundedReadStream(await _inner.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), _maxBytes);

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _inner.Dispose();

        base.Dispose(disposing);
    }
}

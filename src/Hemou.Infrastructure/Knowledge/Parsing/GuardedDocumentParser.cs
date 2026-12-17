using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Formats;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed class GuardedDocumentParser(
    IDocumentParser inner,
    IOptions<FormatRegistryOptions> formatOptions) : IDocumentParser
{
    public string Name => inner.Name;
    public string Version => inner.Version;

    public bool CanParse(FormatDefinition format) => inner.CanParse(format);

    public async Task<ParseOutcome> ParseAsync(
        Stream content,
        ParseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(request);

        var opts = formatOptions.Value;
        var maxBytes = request.Format.MaxBytes ?? opts.DefaultMaxBytes;

        using var buffer = new MemoryStream();
        var chunk = new byte[81_920];
        long totalBytes = 0;
        int read;
        while ((read = await content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            totalBytes += read;
            if (totalBytes > maxBytes)
                return ParseOutcome.Failed("Document exceeds the maximum allowed byte size.");

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        buffer.Position = 0;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(opts.ParseTimeoutSeconds));

        ParseOutcome outcome;
        try
        {
            outcome = await inner.ParseAsync(buffer, request, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ParseOutcome.Failed("Parsing timed out.");
        }

        if (outcome.Status == ParseStatus.Parsed &&
            outcome.Document is { } doc &&
            doc.PageCount > opts.MaxPages)
        {
            return ParseOutcome.Failed($"Document exceeds the maximum allowed page count ({opts.MaxPages}).");
        }

        return outcome;
    }
}

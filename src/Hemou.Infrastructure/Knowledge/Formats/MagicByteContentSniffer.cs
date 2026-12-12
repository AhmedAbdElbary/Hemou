using System.Text;
using Hemou.Application.Knowledge.Formats;
using Hemou.Domain.Knowledge.Formats;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Formats;

public sealed class MagicByteContentSniffer(
    IOptions<FormatRegistryOptions> options,
    ILogger<MagicByteContentSniffer> logger) : IContentSniffer
{
    private static readonly Dictionary<string, string[]> ExpectedMimesByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = ["application/pdf"],
        [".md"] = ["text/markdown", "text/plain"],
        [".markdown"] = ["text/markdown", "text/plain"],
        [".txt"] = ["text/plain"],
        [".csv"] = ["text/csv", "text/plain"],
        [".tsv"] = ["text/tab-separated-values", "text/plain"],
        [".json"] = ["application/json", "text/plain"],
        [".yaml"] = ["application/yaml", "text/yaml", "text/plain"],
        [".yml"] = ["application/yaml", "text/yaml", "text/plain"],
        [".xml"] = ["application/xml", "text/xml", "text/plain"],
        [".html"] = ["text/html", "text/plain"],
        [".htm"] = ["text/html", "text/plain"],
        [".eml"] = ["message/rfc822", "text/plain"],
        [".msg"] = ["application/vnd.ms-outlook", "application/x-ole-storage"],
        [".docx"] = ["application/vnd.openxmlformats-officedocument.wordprocessingml.document", "application/zip"],
        [".xlsx"] = ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/zip"],
        [".pptx"] = ["application/vnd.openxmlformats-officedocument.presentationml.presentation", "application/zip"],
        [".zip"] = ["application/zip"],
        [".png"] = ["image/png"],
        [".jpg"] = ["image/jpeg"],
        [".jpeg"] = ["image/jpeg"],
        [".tiff"] = ["image/tiff"],
        [".tif"] = ["image/tiff"],
        [".gif"] = ["image/gif"],
        [".exe"] = ["application/x-msdownload", "application/x-dosexec"],
        [".dll"] = ["application/x-msdownload", "application/x-dosexec"],
        [".msi"] = ["application/x-msdownload", "application/x-msi"]
    };

    public async Task<SniffResult> SniffAsync(
        Stream content,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var headSize = options.Value.SniffHeadBytes;
        var buffer = new byte[headSize];
        var originalPosition = content.CanSeek ? content.Position : 0;

        int totalRead = 0;
        while (totalRead < headSize)
        {
            var read = await content.ReadAsync(buffer.AsMemory(totalRead, headSize - totalRead), cancellationToken);
            if (read == 0)
                break;
            totalRead += read;
        }

        if (content.CanSeek)
            content.Position = originalPosition;

        var head = buffer.AsSpan(0, totalRead);
        var detectedMime = DetectMimeType(head);
        var declaredExt = Path.GetExtension(fileName).ToLowerInvariant();

        var isMismatch = false;
        string? warning = null;

        if (!string.IsNullOrEmpty(declaredExt) &&
            ExpectedMimesByExtension.TryGetValue(declaredExt, out var expectedMimes) &&
            !expectedMimes.Contains(detectedMime, StringComparer.OrdinalIgnoreCase))
        {
            isMismatch = true;
            warning = $"File extension '{declaredExt}' does not match detected content type '{detectedMime}'.";
            logger.LogWarning(
                "Content type mismatch for extension {Extension}: detected {DetectedMimeType}.",
                declaredExt,
                detectedMime);
        }

        return new SniffResult(detectedMime, declaredExt, isMismatch, warning);
    }

    private static string DetectMimeType(ReadOnlySpan<byte> head)
    {
        if (head.Length == 0)
            return "text/plain";

        if (head.StartsWith("%PDF-"u8))
            return "application/pdf";

        if (head.Length >= 4 && head[0] == 0x50 && head[1] == 0x4B && head[2] == 0x03 && head[3] == 0x04)
            return "application/zip";

        if (head.Length >= 8 &&
            head[0] == 0xD0 && head[1] == 0xCF && head[2] == 0x11 && head[3] == 0xE0 &&
            head[4] == 0xA1 && head[5] == 0xB1 && head[6] == 0x1A && head[7] == 0xE1)
            return "application/x-ole-storage";

        if (head.Length >= 4 &&
            ((head[0] == 0x49 && head[1] == 0x49 && head[2] == 0x2A && head[3] == 0x00) ||
             (head[0] == 0x4D && head[1] == 0x4D && head[2] == 0x00 && head[3] == 0x2A)))
            return "image/tiff";

        if (head.Length >= 2 && head[0] == 0x4D && head[1] == 0x5A)
            return "application/x-msdownload";

        if (head.Length >= 4 && head[0] == 0x7F && head[1] == (byte)'E' && head[2] == (byte)'L' && head[3] == (byte)'F')
            return "application/x-elf";

        if (head.Length >= 8 &&
            head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47 &&
            head[4] == 0x0D && head[5] == 0x0A && head[6] == 0x1A && head[7] == 0x0A)
            return "image/png";

        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
            return "image/jpeg";

        if (head.StartsWith("GIF87a"u8) || head.StartsWith("GIF89a"u8))
            return "image/gif";

        if (LooksLikePlainUtf8Text(head))
            return "text/plain";

        return "application/octet-stream";
    }

    private static bool LooksLikePlainUtf8Text(ReadOnlySpan<byte> head)
    {
        if (head.IndexOf((byte)0x00) >= 0)
            return false;

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        // Trim up to 3 trailing continuation/lead bytes in case the fixed-size head buffer split a multi-byte UTF-8 char.
        for (var trim = 0; trim <= Math.Min(3, head.Length); trim++)
        {
            var slice = head[..(head.Length - trim)];
            if (slice.Length == 0)
                return false;

            try
            {
                _ = utf8.GetCharCount(slice);
                return true;
            }
            catch (DecoderFallbackException)
            {
                // Retry with one fewer trailing byte in case of split multi-byte sequence.
            }
        }

        return false;
    }
}

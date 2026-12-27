using System.Buffers.Binary;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Knowledge.Ocr;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Infrastructure.Ai;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ocr;

public sealed class ImageOcrParser(
    IOcrService ocrService,
    IOptions<OcrOptions> ocrOptions,
    IIngestionAiProviderRouter? router = null) : IDocumentParser
{
    public string Name => "ImageOcr";
    public string Version => "1.0.0";

    public bool CanParse(FormatDefinition format) =>
        string.Equals(format.ParserName, Name, StringComparison.OrdinalIgnoreCase);

    public async Task<ParseOutcome> ParseAsync(
        Stream content,
        ParseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(request);

        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            await content.CopyToAsync(ms, cancellationToken);
            bytes = ms.ToArray();
        }

        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = Path.GetFileNameWithoutExtension(request.FileName)
        };

        var pixels = TryReadMaxImagePixelCount(bytes, ocrOptions.Value.MaxPages);
        if (!pixels.HasValue)
        {
            return ParseOutcome.Failed(
                "Unable to determine image dimensions for MaxPixels enforcement.");
        }

        if (pixels.Value > ocrOptions.Value.MaxPixels)
        {
            return ParseOutcome.Failed(
                $"Image pixel count ({pixels.Value}) exceeds OCR MaxPixels ({ocrOptions.Value.MaxPixels}).");
        }

        var ctx = IngestionAiContext.Current;
        var activeOcr = router is not null && ctx is not null
            ? await router.ResolveOcrServiceAsync(ctx.ProfileName, ctx.SourceName, ctx.DocumentId, cancellationToken)
            : ocrService;

        if (!activeOcr.IsEnabled)
        {
            return ParseOutcome.NeedsOcr(new ParsedDocument(
                [],
                attributes,
                ["Image requires OCR, and OCR is currently disabled."],
                [],
                1));
        }

        await using var ocrStream = new MemoryStream(bytes, writable: false);
        var mime = request.Format.MimeTypes.FirstOrDefault() ?? "image/png";
        var ocrResult = await activeOcr.RecognizeAsync(
            ocrStream,
            new OcrRequest(request.FileName, mime, 1, null),
            cancellationToken);

        if (ocrResult.IsDisabled)
        {
            return ParseOutcome.NeedsOcr(new ParsedDocument(
                [],
                attributes,
                ["Image requires OCR, and OCR is currently disabled."],
                [],
                1));
        }

        if (!ocrResult.Succeeded)
            return ParseOutcome.Failed(ocrResult.ErrorMessage ?? "OCR failed for image.");

        var blocks = ocrResult.Pages
            .Select(p => new ParsedBlock(
                ParsedBlockKind.Paragraph,
                TextSanitizer.Sanitize(p.Text),
                new BlockLocator(PageNumber: p.PageNumber)))
            .Where(b => !string.IsNullOrWhiteSpace(b.Text))
            .ToArray();

        return ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, [], [], 1));
    }

    private static long? TryReadMaxImagePixelCount(ReadOnlySpan<byte> data, int maxIfds)
    {
        // PNG: 8-byte signature + IHDR chunk (width at 16..20, height at 20..24 big-endian)
        if (data.Length >= 24 &&
            data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
        {
            var width = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(16, 4));
            var height = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(20, 4));
            return (long)width * height;
        }

        // JPEG: scan SOF0/SOF2 markers (0xFF 0xC0..0xC2)
        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8)
        {
            var i = 2;
            while (i + 8 < data.Length)
            {
                if (data[i] != 0xFF)
                    break;

                var marker = data[i + 1];
                if (marker is >= 0xC0 and <= 0xC2)
                {
                    var height = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i + 5, 2));
                    var width = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i + 7, 2));
                    return (long)width * height;
                }

                if (i + 3 >= data.Length)
                    break;

                var segLen = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i + 2, 2));
                if (segLen < 2)
                    break;

                i += 2 + segLen;
            }
        }

        // TIFF: II (little-endian) or MM (big-endian) with magic 42, walk all IFDs up to maxIfds
        if (data.Length >= 8 &&
            ((data[0] == 0x49 && data[1] == 0x49 && data[2] == 0x2A && data[3] == 0x00) ||
             (data[0] == 0x4D && data[1] == 0x4D && data[2] == 0x00 && data[3] == 0x2A)))
        {
            var littleEndian = data[0] == 0x49;
            var ifdOffset = ReadUInt32(data.Slice(4, 4), littleEndian);
            var visited = new HashSet<uint>();
            long? maxPixels = null;
            var budget = Math.Max(1, maxIfds);

            while (ifdOffset != 0 && budget-- > 0)
            {
                if (!visited.Add(ifdOffset) || ifdOffset > (uint)data.Length - 2 || ifdOffset > int.MaxValue)
                    return null;

                var offset = (int)ifdOffset;
                var entryCount = ReadUInt16(data.Slice(offset, 2), littleEndian);
                var entriesEnd = offset + 2 + (entryCount * 12);
                if (entriesEnd + 4 > data.Length)
                    return null;

                uint? width = null;
                uint? height = null;

                for (var e = 0; e < entryCount; e++)
                {
                    var entryPos = offset + 2 + (e * 12);
                    var tag = ReadUInt16(data.Slice(entryPos, 2), littleEndian);
                    var fieldType = ReadUInt16(data.Slice(entryPos + 2, 2), littleEndian);
                    var count = ReadUInt32(data.Slice(entryPos + 4, 4), littleEndian);
                    if (count != 1)
                        continue;

                    if (tag == 0x0100) // ImageWidth
                        width = ReadTiffScalar(data.Slice(entryPos + 8, 4), fieldType, littleEndian);
                    else if (tag == 0x0101) // ImageLength
                        height = ReadTiffScalar(data.Slice(entryPos + 8, 4), fieldType, littleEndian);
                }

                if (!width.HasValue || !height.HasValue)
                    return null;

                var pixels = (long)width.Value * height.Value;
                if (!maxPixels.HasValue || pixels > maxPixels.Value)
                    maxPixels = pixels;

                ifdOffset = ReadUInt32(data.Slice(entriesEnd, 4), littleEndian);
            }

            // Fail closed if more unvalidated IFDs remain beyond MaxPages
            if (ifdOffset != 0)
                return null;

            return maxPixels;
        }

        return null;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> span, bool littleEndian) =>
        littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(span) : BinaryPrimitives.ReadUInt16BigEndian(span);

    private static uint ReadUInt32(ReadOnlySpan<byte> span, bool littleEndian) =>
        littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(span) : BinaryPrimitives.ReadUInt32BigEndian(span);

    private static uint? ReadTiffScalar(ReadOnlySpan<byte> valueBytes, ushort fieldType, bool littleEndian) =>
        fieldType switch
        {
            3 => ReadUInt16(valueBytes[..2], littleEndian), // SHORT
            4 => ReadUInt32(valueBytes, littleEndian),      // LONG
            _ => null
        };
}

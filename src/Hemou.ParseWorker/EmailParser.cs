using System.Text;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;
using MimeKit;

namespace Hemou.ParseWorker;

public sealed class EmailParser(HtmlParser htmlParser)
{
    public async Task<ParseWorkerResponse> ParseAsync(
        Stream content,
        string fileName,
        WorkerLimits limits,
        CancellationToken cancellationToken = default,
        int currentDepth = 0,
        int initialEntryCount = 0,
        long initialUncompressedBytes = 0)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(limits);

        if (currentDepth >= limits.ArchiveMaxDepth)
        {
            return new ParseWorkerResponse(
                ParseOutcome.Failed($"Email archive exceeds maximum nesting depth ({limits.ArchiveMaxDepth})."),
                []);
        }

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext != ".eml")
            return new ParseWorkerResponse(ParseOutcome.Failed($"Unsupported email extension '{ext}'; only .eml is parsed."), []);

        return await ParseEmlAsync(content, fileName, limits, currentDepth, initialEntryCount, initialUncompressedBytes, cancellationToken);
    }

    private async Task<ParseWorkerResponse> ParseEmlAsync(
        Stream content,
        string fileName,
        WorkerLimits limits,
        int currentDepth,
        int initialEntryCount,
        long initialUncompressedBytes,
        CancellationToken cancellationToken)
    {
        try
        {
            var message = await MimeMessage.LoadAsync(content, cancellationToken);
            var blocks = new List<ParsedBlock>();
            var warnings = new List<string>();
            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var subject = TextSanitizer.Sanitize(message.Subject);
            attributes["title"] = !string.IsNullOrWhiteSpace(subject)
                ? subject
                : Path.GetFileNameWithoutExtension(fileName);

            var from = TextSanitizer.Sanitize(message.From.ToString());
            var to = TextSanitizer.Sanitize(message.To.ToString());
            var date = message.Date.ToString("O");

            if (!string.IsNullOrWhiteSpace(from))
                attributes["from"] = from;
            if (!string.IsNullOrWhiteSpace(to))
                attributes["to"] = to;

            var headerBlock = $"Subject: {attributes["title"]}\nFrom: {from}\nTo: {to}\nDate: {date}";
            blocks.Add(new ParsedBlock(ParsedBlockKind.Header, headerBlock, new BlockLocator(SectionPath: "Headers")));

            var textBody = TextSanitizer.Sanitize(message.TextBody);
            if (!string.IsNullOrWhiteSpace(textBody))
            {
                blocks.Add(new ParsedBlock(ParsedBlockKind.Paragraph, textBody, new BlockLocator(SectionPath: "Body")));
            }
            else if (!string.IsNullOrWhiteSpace(message.HtmlBody))
            {
                using var htmlStream = new MemoryStream(Encoding.UTF8.GetBytes(message.HtmlBody));
                var htmlOutcome = await htmlParser.ParseAsync(htmlStream, "body.html", limits, cancellationToken);
                if (htmlOutcome.Status == ParseStatus.Parsed && htmlOutcome.Document is not null)
                    blocks.AddRange(htmlOutcome.Document.Blocks);
            }

            var children = new List<ExtractedChildDocument>();
            var attachmentIndex = 0;
            var entryCount = initialEntryCount;
            var cumulativeBytes = initialUncompressedBytes;

            foreach (var attachment in message.Attachments)
            {
                if (children.Count >= limits.MaxEmailAttachments)
                {
                    warnings.Add($"Email attachments truncated at MaxEmailAttachments ({limits.MaxEmailAttachments}).");
                    break;
                }

                entryCount++;
                if (entryCount > limits.ArchiveMaxEntryCount)
                {
                    return new ParseWorkerResponse(
                        ParseOutcome.Failed($"Archive lineage exceeds maximum entry count ({limits.ArchiveMaxEntryCount})."),
                        []);
                }

                attachmentIndex++;
                if (attachment is MimePart part && part.Content is not null)
                {
                    var attName = SanitizeAttachmentName(part.FileName, $"attachment-{attachmentIndex}");
                    using var ms = new MemoryStream();
                    await part.Content.DecodeToAsync(ms, cancellationToken);
                    var bytes = ms.ToArray();
                    cumulativeBytes += bytes.LongLength;
                    if (cumulativeBytes > limits.ArchiveMaxUncompressedBytes)
                    {
                        return new ParseWorkerResponse(
                            ParseOutcome.Failed($"Archive lineage exceeds cumulative uncompressed byte limit ({limits.ArchiveMaxUncompressedBytes} bytes)."),
                            []);
                    }
                    children.Add(new ExtractedChildDocument(
                        attName,
                        attName,
                        part.ContentType?.MimeType ?? "application/octet-stream",
                        Convert.ToBase64String(bytes),
                        bytes.LongLength,
                        currentDepth + 1));
                }
                else if (attachment is MessagePart rfc822 && rfc822.Message is not null)
                {
                    var attName = SanitizeAttachmentName(rfc822.ContentDisposition?.FileName, $"attached-message-{attachmentIndex}.eml");
                    using var ms = new MemoryStream();
                    await rfc822.Message.WriteToAsync(ms, cancellationToken);
                    var bytes = ms.ToArray();
                    cumulativeBytes += bytes.LongLength;
                    if (cumulativeBytes > limits.ArchiveMaxUncompressedBytes)
                    {
                        return new ParseWorkerResponse(
                            ParseOutcome.Failed($"Archive lineage exceeds cumulative uncompressed byte limit ({limits.ArchiveMaxUncompressedBytes} bytes)."),
                            []);
                    }
                    children.Add(new ExtractedChildDocument(
                        attName,
                        attName,
                        "message/rfc822",
                        Convert.ToBase64String(bytes),
                        bytes.LongLength,
                        currentDepth + 1));
                }
            }

            return new ParseWorkerResponse(
                ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, warnings, [], 1)),
                children,
                entryCount,
                cumulativeBytes);
        }
        catch (Exception ex) when (ex is FormatException or IOException or InvalidOperationException)
        {
            return new ParseWorkerResponse(ParseOutcome.Failed($"Malformed EML document: {ex.Message}"), []);
        }
    }

    private static string SanitizeAttachmentName(string? rawName, string fallback)
    {
        var name = Path.GetFileName(rawName ?? string.Empty);
        return string.IsNullOrWhiteSpace(name) ? fallback : name;
    }
}

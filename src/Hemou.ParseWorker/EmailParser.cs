using System.Text;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;
using MimeKit;
using MsgReader.Outlook;

namespace Hemou.ParseWorker;

public sealed class EmailParser(HtmlParser htmlParser)
{
    public async Task<ParseWorkerResponse> ParseAsync(
        Stream content,
        string fileName,
        WorkerLimits limits,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(limits);

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext == ".msg")
            return await ParseMsgAsync(content, fileName, limits, cancellationToken);

        return await ParseEmlAsync(content, fileName, limits, cancellationToken);
    }

    private async Task<ParseWorkerResponse> ParseEmlAsync(
        Stream content,
        string fileName,
        WorkerLimits limits,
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

            foreach (var attachment in message.Attachments)
            {
                if (children.Count >= limits.MaxEmailAttachments)
                {
                    warnings.Add($"Email attachments truncated at MaxEmailAttachments ({limits.MaxEmailAttachments}).");
                    break;
                }

                attachmentIndex++;
                if (attachment is MimePart part && part.Content is not null)
                {
                    var attName = SanitizeAttachmentName(part.FileName, $"attachment-{attachmentIndex}");
                    using var ms = new MemoryStream();
                    await part.Content.DecodeToAsync(ms, cancellationToken);
                    var bytes = ms.ToArray();
                    children.Add(new ExtractedChildDocument(
                        attName,
                        attName,
                        part.ContentType?.MimeType ?? "application/octet-stream",
                        Convert.ToBase64String(bytes),
                        bytes.LongLength));
                }
                else if (attachment is MessagePart rfc822 && rfc822.Message is not null)
                {
                    var attName = SanitizeAttachmentName(rfc822.ContentDisposition?.FileName, $"attached-message-{attachmentIndex}.eml");
                    using var ms = new MemoryStream();
                    await rfc822.Message.WriteToAsync(ms, cancellationToken);
                    var bytes = ms.ToArray();
                    children.Add(new ExtractedChildDocument(
                        attName,
                        attName,
                        "message/rfc822",
                        Convert.ToBase64String(bytes),
                        bytes.LongLength));
                }
            }

            return new ParseWorkerResponse(
                ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, warnings, [], 1)),
                children);
        }
        catch (Exception ex) when (ex is FormatException or IOException or InvalidOperationException)
        {
            return new ParseWorkerResponse(ParseOutcome.Failed($"Malformed EML document: {ex.Message}"), []);
        }
    }

    private async Task<ParseWorkerResponse> ParseMsgAsync(
        Stream content,
        string fileName,
        WorkerLimits limits,
        CancellationToken cancellationToken)
    {
        try
        {
            using var msg = new Storage.Message(content);
            var blocks = new List<ParsedBlock>();
            var warnings = new List<string>();
            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var subject = TextSanitizer.Sanitize(msg.Subject);
            attributes["title"] = !string.IsNullOrWhiteSpace(subject)
                ? subject
                : Path.GetFileNameWithoutExtension(fileName);

            var from = TextSanitizer.Sanitize(msg.Sender?.Email ?? msg.Sender?.DisplayName);
            var to = TextSanitizer.Sanitize(string.Join(", ", msg.Recipients.Select(r => r.Email ?? r.DisplayName)));
            var sentOn = msg.SentOn?.ToString("O") ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(from))
                attributes["from"] = from;
            if (!string.IsNullOrWhiteSpace(to))
                attributes["to"] = to;

            var headerBlock = $"Subject: {attributes["title"]}\nFrom: {from}\nTo: {to}\nDate: {sentOn}";
            blocks.Add(new ParsedBlock(ParsedBlockKind.Header, headerBlock, new BlockLocator(SectionPath: "Headers")));

            var bodyText = TextSanitizer.Sanitize(msg.BodyText);
            if (!string.IsNullOrWhiteSpace(bodyText))
            {
                blocks.Add(new ParsedBlock(ParsedBlockKind.Paragraph, bodyText, new BlockLocator(SectionPath: "Body")));
            }
            else if (!string.IsNullOrWhiteSpace(msg.BodyHtml))
            {
                using var htmlStream = new MemoryStream(Encoding.UTF8.GetBytes(msg.BodyHtml));
                var htmlOutcome = await htmlParser.ParseAsync(htmlStream, "body.html", limits, cancellationToken);
                if (htmlOutcome.Status == ParseStatus.Parsed && htmlOutcome.Document is not null)
                    blocks.AddRange(htmlOutcome.Document.Blocks);
            }

            var children = new List<ExtractedChildDocument>();
            var attachmentIndex = 0;

            foreach (var rawAttachment in msg.Attachments)
            {
                if (rawAttachment is not Storage.Attachment attachment)
                    continue;

                if (children.Count >= limits.MaxEmailAttachments)
                {
                    warnings.Add($"Email attachments truncated at MaxEmailAttachments ({limits.MaxEmailAttachments}).");
                    break;
                }

                attachmentIndex++;
                var attName = SanitizeAttachmentName(attachment.FileName, $"attachment-{attachmentIndex}");
                var bytes = attachment.Data ?? [];
                children.Add(new ExtractedChildDocument(
                    attName,
                    attName,
                    attachment.MimeType ?? "application/octet-stream",
                    Convert.ToBase64String(bytes),
                    bytes.LongLength));
            }

            return new ParseWorkerResponse(
                ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, warnings, [], 1)),
                children);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or FormatException or NotSupportedException)
        {
            return new ParseWorkerResponse(ParseOutcome.Failed($"Malformed MSG document: {ex.Message}"), []);
        }
    }

    private static string SanitizeAttachmentName(string? rawName, string fallback)
    {
        var name = Path.GetFileName(rawName ?? string.Empty);
        return string.IsNullOrWhiteSpace(name) ? fallback : name;
    }
}

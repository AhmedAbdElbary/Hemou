using System.Text;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed class PlainTextDocumentParser : IDocumentParser
{
    public string Name => "PlainText";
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

        using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var raw = await reader.ReadToEndAsync(cancellationToken);
        var sanitized = TextSanitizer.Sanitize(raw);

        var blocks = new List<ParsedBlock>();
        if (!string.IsNullOrEmpty(sanitized))
        {
            var paragraphs = sanitized.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var currentLine = 1;

            foreach (var paragraph in paragraphs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var lineCount = paragraph.Count(c => c == '\n') + 1;
                var endLine = currentLine + lineCount - 1;

                blocks.Add(new ParsedBlock(
                    ParsedBlockKind.Paragraph,
                    paragraph,
                    new BlockLocator(StartLine: currentLine, EndLine: endLine)));

                currentLine = endLine + 2;
            }
        }

        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = Path.GetFileNameWithoutExtension(request.FileName)
        };

        return ParseOutcome.Parsed(new ParsedDocument(
            blocks,
            attributes,
            [],
            [],
            PageCount: 1));
    }
}

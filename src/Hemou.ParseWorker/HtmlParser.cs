using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.ParseWorker;

public sealed class HtmlParser
{
    private static readonly HashSet<string> DangerousTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "noscript", "iframe", "object", "embed", "svg"
    };

    public async Task<ParseOutcome> ParseAsync(
        Stream content,
        string fileName,
        WorkerLimits limits,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(limits);

        var parser = new AngleSharp.Html.Parser.HtmlParser();
        using var document = await parser.ParseDocumentAsync(content, cancellationToken);

        foreach (var el in document.QuerySelectorAll("script, style, noscript, iframe, object, embed").ToArray())
            el.Remove();

        var blocks = new List<ParsedBlock>();
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var title = TextSanitizer.Sanitize(document.Title);
        attributes["title"] = !string.IsNullOrWhiteSpace(title)
            ? title
            : Path.GetFileNameWithoutExtension(fileName);

        var body = document.Body ?? document.DocumentElement;
        if (body is not null)
            ExtractBlocks(body, blocks, limits.MaxTableRows);

        return ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, [], [], 1));
    }

    private static void ExtractBlocks(IElement root, List<ParsedBlock> blocks, int maxTableRows)
    {
        var elements = root.QuerySelectorAll("h1, h2, h3, h4, h5, h6, p, li, pre, blockquote, table");
        var seen = new HashSet<IElement>();

        foreach (var el in elements)
        {
            if (DangerousTags.Contains(el.TagName) || IsInsideCapturedElement(el, seen))
                continue;

            if (el.TagName.Equals("TABLE", StringComparison.OrdinalIgnoreCase))
            {
                seen.Add(el);
                var tableSb = new StringBuilder();
                var rowCount = 0;
                foreach (var tr in el.QuerySelectorAll("tr"))
                {
                    if (rowCount >= maxTableRows)
                        break;

                    var cells = tr.QuerySelectorAll("th, td")
                        .Select(c => TextSanitizer.Sanitize(c.TextContent))
                        .Where(t => !string.IsNullOrWhiteSpace(t))
                        .ToArray();

                    if (cells.Length > 0)
                    {
                        if (tableSb.Length > 0)
                            tableSb.AppendLine();
                        tableSb.Append(string.Join(" | ", cells));
                        rowCount++;
                    }
                }

                if (tableSb.Length > 0)
                    blocks.Add(new ParsedBlock(ParsedBlockKind.Table, tableSb.ToString(), new BlockLocator()));
                continue;
            }

            var text = TextSanitizer.Sanitize(el.TextContent);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            seen.Add(el);
            var kind = el.TagName.Length == 2 && (el.TagName[0] == 'H' || el.TagName[0] == 'h')
                ? ParsedBlockKind.Heading
                : ParsedBlockKind.Paragraph;

            blocks.Add(new ParsedBlock(
                kind,
                text,
                new BlockLocator(SectionPath: kind == ParsedBlockKind.Heading ? text : null)));
        }

        if (blocks.Count == 0)
        {
            var fallback = TextSanitizer.Sanitize(root.TextContent);
            if (!string.IsNullOrWhiteSpace(fallback))
                blocks.Add(new ParsedBlock(ParsedBlockKind.Paragraph, fallback, new BlockLocator()));
        }
    }

    private static bool IsInsideCapturedElement(IElement el, HashSet<IElement> seen)
    {
        var parent = el.ParentElement;
        while (parent is not null)
        {
            if (seen.Contains(parent))
                return true;
            parent = parent.ParentElement;
        }
        return false;
    }
}

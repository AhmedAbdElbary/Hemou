using System.Text;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed class MarkdigDocumentParser : IDocumentParser
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .Build();

    public string Name => "Markdig";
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

        var markdownDoc = Markdown.Parse(sanitized, Pipeline);
        var blocks = new List<ParsedBlock>();
        var headingStack = new string?[7];
        string? title = null;

        foreach (var block in markdownDoc)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var startLine = block.Line + 1;

            switch (block)
            {
                case HeadingBlock heading:
                {
                    var level = Math.Clamp(heading.Level, 1, 6);
                    var headingText = TextSanitizer.Sanitize(ExtractInlineText(heading.Inline));
                    if (string.IsNullOrEmpty(headingText))
                        break;

                    if (level == 1 && title is null)
                        title = headingText;

                    headingStack[level] = headingText;
                    for (var i = level + 1; i <= 6; i++)
                        headingStack[i] = null;

                    var sectionPath = BuildSectionPath(headingStack);
                    blocks.Add(new ParsedBlock(
                        ParsedBlockKind.Heading,
                        headingText,
                        new BlockLocator(StartLine: startLine, EndLine: startLine, SectionPath: sectionPath),
                        HeadingLevel: level,
                        SectionPath: sectionPath));
                    break;
                }

                case ListBlock list:
                {
                    var text = ExtractSourceSlice(sanitized, list.Span);
                    if (!string.IsNullOrEmpty(text))
                    {
                        var sectionPath = BuildSectionPath(headingStack);
                        blocks.Add(new ParsedBlock(
                            ParsedBlockKind.List,
                            text,
                            new BlockLocator(StartLine: startLine, SectionPath: sectionPath),
                            SectionPath: sectionPath));
                    }
                    break;
                }

                case Table table:
                {
                    var text = ExtractSourceSlice(sanitized, table.Span);
                    if (!string.IsNullOrEmpty(text))
                    {
                        var sectionPath = BuildSectionPath(headingStack);
                        blocks.Add(new ParsedBlock(
                            ParsedBlockKind.Table,
                            text,
                            new BlockLocator(StartLine: startLine, SectionPath: sectionPath),
                            SectionPath: sectionPath));
                    }
                    break;
                }

                case ParagraphBlock paragraph:
                {
                    var text = TextSanitizer.Sanitize(ExtractInlineText(paragraph.Inline));
                    if (!string.IsNullOrEmpty(text))
                    {
                        var sectionPath = BuildSectionPath(headingStack);
                        blocks.Add(new ParsedBlock(
                            ParsedBlockKind.Paragraph,
                            text,
                            new BlockLocator(StartLine: startLine, SectionPath: sectionPath),
                            SectionPath: sectionPath));
                    }
                    break;
                }

                case CodeBlock codeBlock:
                {
                    var text = TextSanitizer.Sanitize(codeBlock.Lines.ToString());
                    if (!string.IsNullOrEmpty(text))
                    {
                        var sectionPath = BuildSectionPath(headingStack);
                        blocks.Add(new ParsedBlock(
                            ParsedBlockKind.Paragraph,
                            text,
                            new BlockLocator(StartLine: startLine, SectionPath: sectionPath),
                            SectionPath: sectionPath));
                    }
                    break;
                }
            }
        }

        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = title ?? Path.GetFileNameWithoutExtension(request.FileName)
        };

        return ParseOutcome.Parsed(new ParsedDocument(
            blocks,
            attributes,
            [],
            [],
            PageCount: 1));
    }

    private static string? BuildSectionPath(string?[] headingStack)
    {
        var parts = headingStack.Skip(1).Where(h => !string.IsNullOrEmpty(h)).ToArray();
        return parts.Length == 0 ? null : string.Join(" > ", parts);
    }

    private static string ExtractSourceSlice(string source, SourceSpan span)
    {
        if (span.Start < 0 || span.Length <= 0 || span.Start >= source.Length)
            return string.Empty;

        var length = Math.Min(span.Length, source.Length - span.Start);
        return TextSanitizer.Sanitize(source.Substring(span.Start, length));
    }

    private static string ExtractInlineText(ContainerInline? inline)
    {
        if (inline is null)
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var child in inline)
        {
            switch (child)
            {
                case LiteralInline literal:
                    sb.Append(literal.Content);
                    break;
                case CodeInline code:
                    sb.Append(code.Content);
                    break;
                case LineBreakInline:
                    sb.Append(' ');
                    break;
                case ContainerInline container:
                    sb.Append(ExtractInlineText(container));
                    break;
            }
        }

        return sb.ToString();
    }
}

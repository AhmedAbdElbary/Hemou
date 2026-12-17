using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.ParseWorker;

public sealed class DocxParser
{
    public ParseOutcome Parse(Stream content, string fileName, WorkerLimits limits)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(limits);

        var (isValid, budgetError) = OfficeZipBudgetGuard.ValidateExpandedBudget(content, limits.MaxExpandedOfficeBytes);
        if (!isValid)
            return ParseOutcome.Failed(budgetError ?? "Office expanded byte budget exceeded.");

        try
        {
            using var doc = WordprocessingDocument.Open(content, false);
            var body = doc.MainDocumentPart?.Document?.Body;
            if (body is null)
                return ParseOutcome.Failed("DOCX document has no readable body.");

            var blocks = new List<ParsedBlock>();
            var warnings = new List<string>();
            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var titleProp = TextSanitizer.Sanitize(doc.PackageProperties.Title);
            if (!string.IsNullOrWhiteSpace(titleProp))
                attributes["title"] = titleProp;

            var creatorProp = TextSanitizer.Sanitize(doc.PackageProperties.Creator);
            if (!string.IsNullOrWhiteSpace(creatorProp))
                attributes["author"] = creatorProp;

            var totalTableRows = 0;
            var tableTruncated = false;

            foreach (var element in body.ChildElements)
            {
                if (element is Paragraph paragraph)
                {
                    var text = TextSanitizer.Sanitize(paragraph.InnerText);
                    if (string.IsNullOrWhiteSpace(text))
                        continue;

                    var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
                    var isHeading = !string.IsNullOrWhiteSpace(styleId) &&
                                    (styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) ||
                                     styleId.Equals("Title", StringComparison.OrdinalIgnoreCase));

                    blocks.Add(new ParsedBlock(
                        isHeading ? ParsedBlockKind.Heading : ParsedBlockKind.Paragraph,
                        text,
                        new BlockLocator(SectionPath: isHeading ? text : null)));

                    if (!attributes.ContainsKey("title") && isHeading)
                        attributes["title"] = text;
                }
                else if (element is Table table)
                {
                    var sb = new StringBuilder();
                    foreach (var row in table.Elements<TableRow>())
                    {
                        if (totalTableRows >= limits.MaxTableRows)
                        {
                            tableTruncated = true;
                            break;
                        }

                        var cells = row.Elements<TableCell>()
                            .Select(c => TextSanitizer.Sanitize(c.InnerText))
                            .ToArray();

                        if (cells.Length > 0 && cells.Any(c => !string.IsNullOrWhiteSpace(c)))
                        {
                            if (sb.Length > 0)
                                sb.AppendLine();
                            sb.Append(string.Join(" | ", cells));
                            totalTableRows++;
                        }
                    }

                    if (sb.Length > 0)
                    {
                        blocks.Add(new ParsedBlock(
                            ParsedBlockKind.Table,
                            sb.ToString(),
                            new BlockLocator()));
                    }
                }
            }

            if (tableTruncated)
                warnings.Add($"Table rows truncated at MaxTableRows ({limits.MaxTableRows}).");

            if (!attributes.ContainsKey("title"))
                attributes["title"] = Path.GetFileNameWithoutExtension(fileName);

            return ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, warnings, [], 1));
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or FormatException)
        {
            return ParseOutcome.Failed($"Malformed DOCX document: {ex.Message}");
        }
    }
}

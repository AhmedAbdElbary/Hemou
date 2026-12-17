using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Presentation;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;
using A = DocumentFormat.OpenXml.Drawing;

namespace Hemou.ParseWorker;

public sealed class PptxParser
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
            using var doc = PresentationDocument.Open(content, false);
            var presentationPart = doc.PresentationPart;
            var slideIds = presentationPart?.Presentation?.SlideIdList?.Elements<SlideId>().ToList();
            if (presentationPart is null || slideIds is null)
                return ParseOutcome.Failed("PPTX presentation has no readable slides.");

            var blocks = new List<ParsedBlock>();
            var warnings = new List<string>();
            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var titleProp = TextSanitizer.Sanitize(doc.PackageProperties.Title);
            attributes["title"] = !string.IsNullOrWhiteSpace(titleProp)
                ? titleProp
                : Path.GetFileNameWithoutExtension(fileName);

            var slideNumber = 0;
            foreach (var slideId in slideIds)
            {
                var relId = slideId.RelationshipId?.Value;
                if (string.IsNullOrWhiteSpace(relId))
                    continue;

                if (presentationPart.GetPartById(relId) is not SlidePart slidePart)
                    continue;

                slideNumber++;
                if (slideNumber > limits.MaxPages)
                {
                    warnings.Add($"Slides truncated at MaxPages ({limits.MaxPages}).");
                    break;
                }

                var slideText = ExtractTextFromSlidePart(slidePart);
                if (!string.IsNullOrWhiteSpace(slideText))
                {
                    blocks.Add(new ParsedBlock(
                        ParsedBlockKind.Paragraph,
                        slideText,
                        new BlockLocator(PageNumber: slideNumber, SectionPath: $"Slide {slideNumber}")));
                }

                var notesPart = slidePart.NotesSlidePart;
                if (notesPart?.NotesSlide is not null)
                {
                    var notesText = ExtractAllDrawingText(notesPart.NotesSlide);
                    if (!string.IsNullOrWhiteSpace(notesText))
                    {
                        blocks.Add(new ParsedBlock(
                            ParsedBlockKind.Paragraph,
                            $"[Speaker Notes] {notesText}",
                            new BlockLocator(PageNumber: slideNumber, SectionPath: $"Slide {slideNumber} Notes")));
                    }
                }
            }

            return ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, warnings, [], Math.Max(1, slideNumber)));
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or FormatException)
        {
            return ParseOutcome.Failed($"Malformed PPTX document: {ex.Message}");
        }
    }

    private static string ExtractTextFromSlidePart(SlidePart slidePart)
    {
        if (slidePart.Slide is null)
            return string.Empty;

        return ExtractAllDrawingText(slidePart.Slide);
    }

    private static string ExtractAllDrawingText(DocumentFormat.OpenXml.OpenXmlElement root)
    {
        var sb = new StringBuilder();
        foreach (var paragraph in root.Descendants<A.Paragraph>())
        {
            var line = string.Concat(paragraph.Descendants<A.Text>().Select(t => t.Text));
            var sanitized = TextSanitizer.Sanitize(line);
            if (!string.IsNullOrWhiteSpace(sanitized))
            {
                if (sb.Length > 0)
                    sb.AppendLine();
                sb.Append(sanitized);
            }
        }

        return sb.ToString();
    }
}

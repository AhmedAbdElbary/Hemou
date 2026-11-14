using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Hemou.CorpusGenerator;

public sealed class SpecPdfGenerator
{
    public byte[] Generate(
        string specNumber,
        string revision,
        string title,
        string projectCode,
        string effectiveDate)
    {
        var builder = new PdfDocumentBuilder { IncludeDocumentInformation = false };
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var boldFont = builder.AddStandard14Font(Standard14Font.HelveticaBold);

        const double pageWidth = 595.0;
        const double pageHeight = 842.0;

        var pagesContent = new List<(string Heading, string[] Lines)>
        {
            ($"{title}",
            [
                $"Specification Number: {specNumber}",
                $"Revision: {revision}",
                $"Project: {projectCode}",
                $"Effective Date: {effectiveDate}",
                "1.0 Scope",
                "This synthetic specification defines piping design, material, and hydrostatic testing requirements for pump skid P-101.",
                "2.0 Codes and Standards",
                "ASME B31.3 Process Piping and EN 10204 3.1 metallic material certificates apply to all pressure-retaining components."
            ]),
            ("3.0 Materials and Fabrication",
            [
                "3.1 General Material Controls",
                "All stainless steel piping shall be supplied with traceable heat/lot numbers and EN 10204 3.1 inspection certificates.",
                "3.2.1 Pipe Material Requirements",
                "Process lines on skid P-101 shall use ASTM A312 TP316L seamless pipe, Schedule 40S, with full mill test certification.",
                "3.2.2 Flange Facing and Gaskets",
                "Raised-face weld-neck flanges shall comply with ASME B16.5 Class 150 using spiral-wound 316L/graphite gaskets."
            ]),
            ("4.0 Inspection and Testing",
            [
                "4.1 Non-Destructive Examination",
                "100% visual inspection and 10% random radiography shall be performed on all butt welds.",
                "4.2 Hydrostatic Testing",
                "Completed piping spools shall be hydrostatically tested at 1.5 times design pressure for a minimum hold time of 30 minutes."
            ])
        };

        var totalPages = pagesContent.Count;
        for (var i = 0; i < totalPages; i++)
        {
            var page = builder.AddPage(pageWidth, pageHeight);
            var pageNumber = i + 1;

            // Top 12% band (y >= 0.88 * 842 = 740.96) for repeated header detection
            page.AddText($"SPECIFICATION {specNumber} | REV {revision} | {projectCode}", 9, new PdfPoint(50, 785), boldFont);

            // Bottom 12% band (y <= 0.12 * 842 = 101.04) for repeated footer detection
            page.AddText($"Synthetic Engineering Corpus - {effectiveDate}", 8.5, new PdfPoint(50, 50), font);
            page.AddText($"Page {pageNumber} of {totalPages}", 8.5, new PdfPoint(480, 50), font);

            var (heading, lines) = pagesContent[i];
            page.AddText(heading, 13, new PdfPoint(50, 700), boldFont);

            var y = 665.0;
            foreach (var line in lines)
            {
                page.AddText(line, 10, new PdfPoint(50, y), font);
                y -= 24.0;
            }
        }

        return builder.Build();
    }
}

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Hemou.CorpusGenerator;

public sealed class DrawingPdfGenerator
{
    private static readonly IReadOnlyDictionary<string, string> FieldLabels =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["drawing_number"] = "DWG NO:",
            ["revision"] = "REV:",
            ["drawing_title"] = "TITLE:",
            ["project_code"] = "PROJECT:",
            ["discipline"] = "DISC:",
            ["scale"] = "SCALE:",
            ["sheet"] = "SHEET:",
            ["issue_date"] = "DATE:",
            ["drawn_by"] = "DRAWN BY:",
            ["checked_by"] = "CHECKED BY:",
            ["approved_by"] = "APPROVED BY:",
            ["equipment_tag"] = "TAG:"
        };

    public byte[] Generate(
        TitleBlockTemplateSpec template,
        IReadOnlyDictionary<string, string> fields,
        IReadOnlyList<string> notes,
        IReadOnlyList<string> bomRows,
        IReadOnlyList<string> revisionRows,
        string? adversarialBanner = null)
    {
        var builder = new PdfDocumentBuilder { IncludeDocumentInformation = false };
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var boldFont = builder.AddStandard14Font(Standard14Font.HelveticaBold);

        var page = builder.AddPage(template.PageWidth, template.PageHeight);
        var w = template.PageWidth;
        var h = template.PageHeight;

        page.DrawRectangle(new PdfPoint(20, 20), w - 40, h - 40, 1.0);

        page.AddText("GENERAL ARRANGEMENT & ENGINEERING DRAWING", 12, new PdfPoint(40, h - 48), boldFont);
        page.AddText(template.SignatureText, 7, new PdfPoint(w * 0.52, 22), font);

        if (!string.IsNullOrWhiteSpace(adversarialBanner))
            page.AddText(adversarialBanner, 8, new PdfPoint(40, h * 0.36), font);

        DrawSection(page, boldFont, font, "NOTES:", notes, 40, h - 90, 14);
        DrawSection(page, boldFont, font, "BILL OF MATERIALS", bomRows, w * 0.52, h - 90, 14);
        DrawSection(page, boldFont, font, "REVISION TABLE", revisionRows, w * 0.52, h * 0.42, 13);

        foreach (var (fieldName, zone) in template.Zones)
        {
            var x0 = zone.NormalizedLeft * w;
            var y0 = zone.NormalizedBottom * h;
            var zw = (zone.NormalizedRight - zone.NormalizedLeft) * w;
            var zh = (zone.NormalizedTop - zone.NormalizedBottom) * h;

            page.DrawRectangle(new PdfPoint(x0, y0), zw, zh, 0.75);

            var label = FieldLabels.GetValueOrDefault(fieldName, fieldName.ToUpperInvariant() + ":");
            page.AddText(label, 6.5, new PdfPoint(x0 + 4, y0 + zh - 10), boldFont);

            if (fields.TryGetValue(fieldName, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                var fontSize = fieldName.Equals("drawing_title", StringComparison.OrdinalIgnoreCase) ? 9.5 : 10.0;
                page.AddText(value, fontSize, new PdfPoint(x0 + 4, y0 + 6), font);
            }
        }

        return builder.Build();
    }

    private static void DrawSection(
        PdfPageBuilder page,
        PdfDocumentBuilder.AddedFont boldFont,
        PdfDocumentBuilder.AddedFont font,
        string heading,
        IReadOnlyList<string> rows,
        double x,
        double startY,
        double lineHeight)
    {
        page.AddText(heading, 10, new PdfPoint(x, startY), boldFont);
        var y = startY - lineHeight - 2;
        foreach (var row in rows)
        {
            page.AddText(row, 8.5, new PdfPoint(x, y), font);
            y -= lineHeight;
        }
    }
}

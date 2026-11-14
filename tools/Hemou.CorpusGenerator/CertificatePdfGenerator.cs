using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Hemou.CorpusGenerator;

public sealed class CertificatePdfGenerator
{
    public byte[] Generate(
        string certificateNumber,
        string certificateType,
        string issuer,
        string standard,
        string materialGrade,
        string heatLotNumber,
        string inspectorName,
        string issueDate,
        string expiryDate)
    {
        var builder = new PdfDocumentBuilder { IncludeDocumentInformation = false };
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var boldFont = builder.AddStandard14Font(Standard14Font.HelveticaBold);

        const double pageWidth = 595.0;
        const double pageHeight = 842.0;

        var page = builder.AddPage(pageWidth, pageHeight);
        page.DrawRectangle(new PdfPoint(35, 35), pageWidth - 70, pageHeight - 70, 1.0);

        page.AddText("MATERIAL TEST CERTIFICATE", 15, new PdfPoint(55, 765), boldFont);
        page.AddText($"Standard: {standard}", 11, new PdfPoint(55, 740), boldFont);

        var rows = new (string Label, string Value)[]
        {
            ("Certificate Number:", certificateNumber),
            ("Certificate Type:", certificateType),
            ("Issuer:", issuer),
            ("Standard:", standard),
            ("Material Grade:", materialGrade),
            ("Heat / Lot Number:", heatLotNumber),
            ("Inspector:", inspectorName),
            ("Issue Date:", issueDate),
            ("Expiry Date:", expiryDate)
        };

        var y = 685.0;
        foreach (var (label, value) in rows)
        {
            page.AddText(label, 10.5, new PdfPoint(55, y), boldFont);
            page.AddText(value, 10.5, new PdfPoint(220, y), font);
            y -= 28.0;
        }

        page.AddText("Chemical & Mechanical Verification", 11, new PdfPoint(55, y - 20), boldFont);
        page.AddText(
            $"Certified in accordance with {standard} for pump skid P-101 pressure piping components.",
            10,
            new PdfPoint(55, y - 42),
            font);
        page.AddText(
            "Tensile Strength: 585 MPa | Yield Strength: 290 MPa | Elongation: 48% | PMI: Passed",
            10,
            new PdfPoint(55, y - 62),
            font);

        return builder.Build();
    }
}

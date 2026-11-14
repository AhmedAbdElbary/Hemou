using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Extraction;
using Hemou.SharedKernel;

namespace Hemou.Domain.Tests;

public sealed class DocumentExtractionTests
{
    [Fact]
    public void ApplyExtractedFields_NeverOverwritesHumanCorrectedField()
    {
        var doc = Document.StoreAtL0(
            Guid.NewGuid(),
            "src",
            "ext-1",
            "Drawing",
            "dwg.pdf",
            ".pdf",
            "application/pdf",
            MimeType.Parse("application/pdf"),
            ByteSize.From(100),
            BlobHash.Parse(new string('a', 64)),
            ContentHash.Parse(new string('a', 64)),
            AccessControlList.Create([Principal.Parse("group:engineering")]));

        doc.MarkParsed("PdfPig", "1.0.0", "Drawing", "Drawing");

        var bbox = BoundingBox.Create(0.7, 0.04, 0.9, 0.09, 1190, 842);
        doc.ApplyExtractedFields(
            [
                new ExtractedFieldInput("drawing_number", "1234-ME-DWG-001", "1234-ME-DWG-001", 0.95, ExtractionMethod.ZoneTemplate, 1, bbox, false),
                new ExtractedFieldInput("revision", "A", "A", 0.60, ExtractionMethod.LabelPosition, 1, bbox, false)
            ],
            "1.0.0");

        doc.ApplyHumanFieldCorrection("revision", "B", "B", "user:controller");

        doc.ApplyExtractedFields(
            [
                new ExtractedFieldInput("drawing_number", "1234-ME-DWG-001", "1234-ME-DWG-001", 0.98, ExtractionMethod.ZoneTemplate, 1, bbox, false),
                new ExtractedFieldInput("revision", "A", "A", 0.99, ExtractionMethod.ZoneTemplate, 1, bbox, false)
            ],
            "1.1.0");

        var rev = doc.ExtractedFields.Single(f => f.FieldName == "revision");
        Assert.True(rev.IsHumanCorrected);
        Assert.Equal("B", rev.Value);
        Assert.Equal("user:controller", rev.CorrectedBy);
        Assert.Equal("B", doc.Metadata["revision"]);
    }

    [Fact]
    public void ApplyExtractedFields_RejectsForbiddenAclKeys_AndPreservesAcl()
    {
        var originalAcl = AccessControlList.Create([Principal.Parse("group:engineering")]);
        var doc = Document.StoreAtL0(
            Guid.NewGuid(),
            "src",
            "ext-2",
            "Drawing",
            "dwg.pdf",
            ".pdf",
            "application/pdf",
            MimeType.Parse("application/pdf"),
            ByteSize.From(100),
            BlobHash.Parse(new string('b', 64)),
            ContentHash.Parse(new string('b', 64)),
            originalAcl);

        doc.MarkParsed("PdfPig", "1.0.0", "Drawing", "Drawing");
        var bbox = BoundingBox.Create(0.1, 0.1, 0.5, 0.5, 1190, 842);

        Assert.Throws<InvalidOperationException>(() => doc.ApplyExtractedFields(
            [new ExtractedFieldInput("allowed_principals", "[\"public\"]", "[\"public\"]", 0.99, ExtractionMethod.ZoneTemplate, 1, bbox, false)],
            "1.0.0"));

        Assert.Equal(originalAcl.AllowedPrincipals, doc.Acl.AllowedPrincipals);
    }
}

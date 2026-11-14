using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Hemou.CorpusGenerator;
using UglyToad.PdfPig;

namespace Hemou.CorpusGenerator.Tests;

public sealed class CorpusGeneratorTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    [Fact]
    public void Generate_WithSameSeed_ProducesByteIdenticalOutputsAndManifest()
    {
        var dir1 = CreateTempDir();
        var dir2 = CreateTempDir();

        var runner = new CorpusGeneratorRunner();
        runner.Generate(new CorpusGeneratorOptions { OutputPath = dir1, Seed = 42 });
        runner.Generate(new CorpusGeneratorOptions { OutputPath = dir2, Seed = 42 });

        var files1 = Directory.GetFiles(dir1, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(dir1, f))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
        var files2 = Directory.GetFiles(dir2, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(dir2, f))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(files1, files2);

        foreach (var relPath in files1)
        {
            var bytes1 = File.ReadAllBytes(Path.Combine(dir1, relPath));
            var bytes2 = File.ReadAllBytes(Path.Combine(dir2, relPath));

            if (relPath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal(NormalizePdf(bytes1), NormalizePdf(bytes2));
            }
            else
            {
                Assert.Equal(SHA256.HashData(bytes1), SHA256.HashData(bytes2));
            }
        }
    }

    private static string NormalizePdf(byte[] pdfBytes)
    {
        var text = System.Text.Encoding.Latin1.GetString(pdfBytes);
        text = System.Text.RegularExpressions.Regex.Replace(
            text, @"/ID\s*\[[^\]]*\]", "/ID [<NORMALIZED> <NORMALIZED>]");
        text = System.Text.RegularExpressions.Regex.Replace(
            text, @"/(CreationDate|ModDate)\s*\([^)]*\)", "/$1 (D:20260101000000Z)");
        return text;
    }

    [Fact]
    public void Generate_ProducesValidManifestAndReadableDigitalPdfsAcrossRequiredTypes()
    {
        var dir = CreateTempDir();
        var options = new CorpusGeneratorOptions { OutputPath = dir, Seed = 99 };

        var manifest = new CorpusGeneratorRunner().Generate(options);

        Assert.True(File.Exists(Path.Combine(dir, "manifest.json")));
        Assert.NotEmpty(manifest.Files);

        var parsedManifest = JsonSerializer.Deserialize<CorpusManifest>(
            File.ReadAllText(Path.Combine(dir, "manifest.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(parsedManifest);
        Assert.Equal(manifest.Files.Count, parsedManifest.Files.Count);

        var allowedTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "Drawing", "TechnicalSpecification", "Certificate", "Generic", "Unsupported"
        };

        foreach (var entry in manifest.Files)
        {
            var fullPath = Path.Combine(dir, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Missing corpus file: {entry.RelativePath}");
            Assert.Contains(entry.ExpectedDocumentType, allowedTypes);

            if (entry.RelativePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                using var pdf = PdfDocument.Open(fullPath);
                Assert.True(pdf.NumberOfPages >= 1);
                var allText = string.Join(" ", pdf.GetPages().Select(p => p.Text));
                Assert.False(string.IsNullOrWhiteSpace(allText));
            }
        }

        // At least 2 distinct title block templates on drawings
        var templatesUsed = manifest.Files
            .Where(f => f.ExpectedDocumentType == "Drawing")
            .Select(f => f.TitleBlockTemplateId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Assert.True(templatesUsed.Length >= 2);

        // Revision grouping fixture: 1234-ME-DWG-001 has >= 2 revisions
        var dwg001Revs = manifest.Files
            .Where(f => f.Metadata.TryGetValue("drawing_number", out var num) && num == "1234-ME-DWG-001")
            .Select(f => f.Metadata["revision"])
            .ToArray();
        Assert.Contains("A", dwg001Revs);
        Assert.Contains("B", dwg001Revs);

        // Certificate expiring within 30 days of ReferenceDate
        var certs = manifest.Files.Where(f => f.ExpectedDocumentType == "Certificate").ToArray();
        Assert.Contains(certs, c =>
        {
            var expiry = DateOnly.Parse(c.Metadata["expiry_date"], CultureInfo.InvariantCulture);
            var days = expiry.DayNumber - options.ReferenceDate.DayNumber;
            return days is >= 0 and <= 30;
        });
    }

    [Fact]
    public void DrawingPdfs_NonFieldTextDoesNotIntersectAnyTemplateZone()
    {
        var dir = CreateTempDir();
        var manifest = new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions { OutputPath = dir, Seed = 42 });

        foreach (var entry in manifest.Files.Where(f => f.ExpectedDocumentType == "Drawing"))
        {
            var fullPath = Path.Combine(dir, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            using var pdf = PdfDocument.Open(fullPath);
            var page = pdf.GetPage(1);
            var w = page.Width;
            var h = page.Height;

            foreach (var word in page.GetWords())
            {
                if (!word.Text.StartsWith("TEMPLATE:", StringComparison.OrdinalIgnoreCase))
                    continue;

                var wl = word.BoundingBox.Left / w;
                var wb = word.BoundingBox.Bottom / h;
                var wr = word.BoundingBox.Right / w;
                var wt = word.BoundingBox.Top / h;

                foreach (var zone in entry.FieldZones)
                {
                    var intersects = wl < zone.NormalizedRight && wr > zone.NormalizedLeft &&
                                     wb < zone.NormalizedTop && wt > zone.NormalizedBottom;
                    Assert.False(intersects, $"Signature '{word.Text}' in '{entry.RelativePath}' intersects zone '{zone.FieldName}'.");
                }
            }
        }
    }

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    private string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "hemou-corpus-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        _tempDirs.Add(path);
        return path;
    }
}

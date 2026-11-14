using Hemou.Application.Knowledge.Parsing;
using Hemou.CorpusGenerator;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Parsing;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class TypeSpecificChunkersTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"hemou-chunk-{Guid.NewGuid():N}");

    [Fact]
    public async Task DrawingChunker_EmitsCardNotesBomAndRevisionTableChunksWithExactLocators()
    {
        var manifest = new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions { OutputPath = _tempDir, Seed = 42 });
        var entry = manifest.Files.Single(f => f.RelativePath.EndsWith("1234-ME-DWG-001-rev-B.pdf", StringComparison.OrdinalIgnoreCase));

        var parser = new PdfPigDocumentParser(Options.Create(new ParsingOptions()), Options.Create(new FormatRegistryOptions { MaxPages = 500 }));
        await using var stream = File.OpenRead(Path.Combine(_tempDir, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
        var parsed = (await parser.ParseAsync(stream, new ParseRequest("dwg.pdf", new FormatDefinition("pdf", [".pdf"], ["application/pdf"], true, null, "PdfPig")))).Document!;

        var chunker = new DrawingChunker(new CharsPerTokenTokenCounter(Options.Create(new TokenCounterOptions { CharsPerToken = 3.5 })));
        var chunks = chunker.Chunk(parsed, new ChunkingBudget(400, 512, 50), "1234-ME-DWG-001", entry.Metadata);

        Assert.Contains(chunks, c => c.SectionPath == "title-block");
        Assert.Contains(chunks, c => c.SectionPath == "notes" && c.Content.Contains("Nozzle", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(chunks, c => c.SectionPath == "bom" && c.Content.Contains("Centrifugal Process Pump", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(chunks, c => c.SectionPath == "revision-table" && c.Content.Contains("Nozzle elevation updated", StringComparison.OrdinalIgnoreCase));

        foreach (var chunk in chunks)
        {
            Assert.Equal(1, chunk.PageNumber);
            Assert.NotNull(chunk.BboxLeft);
            Assert.NotNull(chunk.BboxBottom);
            Assert.NotNull(chunk.BboxRight);
            Assert.NotNull(chunk.BboxTop);
            Assert.Contains("1234-ME-DWG-001", chunk.EmbeddingText);
        }
    }

    [Fact]
    public async Task SpecificationClauseChunker_EmitsOneChunkPerNumberedClause()
    {
        var manifest = new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions { OutputPath = _tempDir, Seed = 42 });
        var entry = manifest.Files.Single(f => f.ExpectedDocumentType == "TechnicalSpecification");

        var parser = new PdfPigDocumentParser(Options.Create(new ParsingOptions()), Options.Create(new FormatRegistryOptions { MaxPages = 500 }));
        await using var stream = File.OpenRead(Path.Combine(_tempDir, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
        var parsed = (await parser.ParseAsync(stream, new ParseRequest("spec.pdf", new FormatDefinition("pdf", [".pdf"], ["application/pdf"], true, null, "PdfPig")))).Document!;

        var chunker = new SpecificationClauseChunker(new CharsPerTokenTokenCounter(Options.Create(new TokenCounterOptions { CharsPerToken = 3.5 })));
        var chunks = chunker.Chunk(parsed, new ChunkingBudget(400, 512, 50), "SP-200", entry.Metadata);

        Assert.Contains(chunks, c => c.SectionPath == "clause:3.2.1" && c.Content.Contains("TP316L"));
        Assert.Contains(chunks, c => c.SectionPath == "clause:4.2" && c.Content.Contains("Hydrostatic Testing"));
        Assert.All(chunks, c => Assert.Contains("SP-200", c.EmbeddingText));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}

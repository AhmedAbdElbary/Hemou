using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Domain.Retrieval;
using RetrievalBudget = Hemou.Domain.Retrieval.ChunkingBudget;

namespace Hemou.Domain.Tests;

public sealed class ChunkingAndProfileTests
{
    [Theory]
    [InlineData(50, 100, -1)]
    [InlineData(50, 100, 50)]
    [InlineData(100, 80, 10)]
    public void ChunkingBudget_InvalidValues_Throw(int target, int max, int overlap)
    {
        Assert.ThrowsAny<ArgumentException>(() => new RetrievalBudget(target, max, overlap));
        Assert.ThrowsAny<ArgumentException>(() => new Hemou.Domain.Knowledge.Chunking.ChunkingBudget(target, max, overlap));
    }

    [Fact]
    public void ChunkProjection_Create_ValidatesEmbeddingDimensionsAndAcl()
    {
        var profile = new IndexProfile("docs", "qwen3-embedding:0.6b", 4, "english", new RetrievalBudget(400, 512, 50));
        var locator = new ChunkLocator(PageNumber: 1);

        Assert.Throws<ArgumentException>(() =>
            ChunkProjection.Create(Guid.NewGuid(), Guid.NewGuid(), 0, "text", locator, new float[3], profile, ["role:eng"], 1));

        Assert.Throws<ArgumentException>(() =>
            ChunkProjection.Create(Guid.NewGuid(), Guid.NewGuid(), 0, "text", locator, new float[4], profile, [], 1));

        var valid = ChunkProjection.Create(Guid.NewGuid(), Guid.NewGuid(), 0, "text", locator, new float[4], profile, ["role:eng"], 1);
        Assert.Equal("Generic", valid.DocumentType);
        Assert.True(valid.IsCurrentRevision);
    }

    [Fact]
    public void GenericDocumentClassifier_ReturnsGeneric()
    {
        var classifier = new GenericDocumentClassifier();
        var doc = new ParsedDocument([], new Dictionary<string, string>(), [], [], 1);

        Assert.Equal("Generic", classifier.Classify(doc, "drawing.pdf"));
    }
}

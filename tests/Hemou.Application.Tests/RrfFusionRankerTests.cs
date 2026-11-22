using Hemou.Application.Retrieval;
using Hemou.Domain.Retrieval;

namespace Hemou.Application.Tests;

public sealed class RrfFusionRankerTests
{
    private readonly RrfFusionRanker _ranker = new();

    [Fact]
    public void Fuse_UsesOneBasedRanksAndK60_AndDeduplicatesChunks()
    {
        var sharedId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var vecOnlyId = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var ftsOnlyId = Guid.Parse("00000000-0000-0000-0000-000000000003");

        var vectorCandidates = new[]
        {
            MakeCandidate(vecOnlyId, vectorScore: 0.95, ftsScore: null),
            MakeCandidate(sharedId, vectorScore: 0.80, ftsScore: null)
        };

        var ftsCandidates = new[]
        {
            MakeCandidate(sharedId, vectorScore: null, ftsScore: 0.90),
            MakeCandidate(ftsOnlyId, vectorScore: null, ftsScore: 0.50)
        };

        var fused = _ranker.Fuse(vectorCandidates, ftsCandidates, vectorWeight: 1.0, ftsWeight: 1.0, k: 60);

        Assert.Equal(3, fused.Count);
        Assert.Equal(sharedId, fused[0].ChunkId);
        Assert.Equal((1.0 / 62.0) + (1.0 / 61.0), fused[0].RrfScore, precision: 12);
        Assert.Equal(0.80, fused[0].VectorScore);
        Assert.Equal(0.90, fused[0].FtsScore);

        Assert.Equal(vecOnlyId, fused[1].ChunkId);
        Assert.Equal(1.0 / 61.0, fused[1].RrfScore, precision: 12);

        Assert.Equal(ftsOnlyId, fused[2].ChunkId);
        Assert.Equal(1.0 / 62.0, fused[2].RrfScore, precision: 12);
    }

    [Fact]
    public void Fuse_AppliesDeterministicTieBreaks_VectorThenFtsThenChunkId()
    {
        var idLow = Guid.Parse("00000000-0000-0000-0000-00000000000a");
        var idHigh = Guid.Parse("00000000-0000-0000-0000-00000000000b");

        // Both have rank 1 in their respective lists -> identical RRF score 1/61
        var vectorCandidates = new[] { MakeCandidate(idHigh, vectorScore: 0.91, ftsScore: null) };
        var ftsCandidates = new[] { MakeCandidate(idLow, vectorScore: null, ftsScore: 0.99) };

        var fused = _ranker.Fuse(vectorCandidates, ftsCandidates);
        Assert.Equal(idHigh, fused[0].ChunkId);
        Assert.Equal(idLow, fused[1].ChunkId);

        // Identical RRF score and identical VectorScore -> tie-break by ChunkId ascending
        var vectorTie = new[]
        {
            MakeCandidate(idHigh, vectorScore: 0.50, ftsScore: null),
            MakeCandidate(idLow, vectorScore: 0.50, ftsScore: null)
        };
        var ftsTie = new[]
        {
            MakeCandidate(idLow, vectorScore: null, ftsScore: 0.40),
            MakeCandidate(idHigh, vectorScore: null, ftsScore: 0.40)
        };

        var tied = _ranker.Fuse(vectorTie, ftsTie);
        Assert.Equal(idLow, tied[0].ChunkId);
        Assert.Equal(idHigh, tied[1].ChunkId);
    }

    [Fact]
    public void Fuse_DoesNotFilterLowScores_KeptSeparateFromAbstention()
    {
        var lowScoreId = Guid.NewGuid();
        var fused = _ranker.Fuse(
            [MakeCandidate(lowScoreId, vectorScore: 0.01, ftsScore: null)],
            []);

        Assert.Single(fused);
        Assert.Equal(lowScoreId, fused[0].ChunkId);
    }

    private static RetrievalCandidate MakeCandidate(Guid chunkId, double? vectorScore, double? ftsScore) =>
        new(
            chunkId,
            Guid.NewGuid(),
            0,
            "Sample content",
            new ChunkLocator(PageNumber: 1),
            "Sample Doc",
            "Drawing",
            "B",
            true,
            "docs-dev",
            vectorScore,
            ftsScore);
}

using Hemou.Domain.Retrieval;

namespace Hemou.Application.Retrieval;

public sealed class RrfFusionRanker
{
    public IReadOnlyList<RetrievalCandidate> Fuse(
        IReadOnlyList<RetrievalCandidate> vectorCandidates,
        IReadOnlyList<RetrievalCandidate> ftsCandidates,
        double vectorWeight = 1.0,
        double ftsWeight = 1.0,
        int k = 60,
        int? topK = null)
    {
        ArgumentNullException.ThrowIfNull(vectorCandidates);
        ArgumentNullException.ThrowIfNull(ftsCandidates);

        if (k <= 0)
            throw new ArgumentOutOfRangeException(nameof(k), "RRF k must be positive.");

        if (vectorWeight < 0)
            throw new ArgumentOutOfRangeException(nameof(vectorWeight), "Vector weight cannot be negative.");

        if (ftsWeight < 0)
            throw new ArgumentOutOfRangeException(nameof(ftsWeight), "FTS weight cannot be negative.");

        var fused = new Dictionary<Guid, RetrievalCandidate>();

        for (var i = 0; i < vectorCandidates.Count; i++)
        {
            var candidate = vectorCandidates[i];
            var contribution = vectorWeight / (k + (i + 1));

            if (fused.TryGetValue(candidate.ChunkId, out var existing))
            {
                fused[candidate.ChunkId] = existing with
                {
                    VectorScore = existing.VectorScore ?? candidate.VectorScore,
                    RrfScore = existing.RrfScore + contribution
                };
            }
            else
            {
                fused[candidate.ChunkId] = candidate with
                {
                    RrfScore = contribution
                };
            }
        }

        for (var i = 0; i < ftsCandidates.Count; i++)
        {
            var candidate = ftsCandidates[i];
            var contribution = ftsWeight / (k + (i + 1));

            if (fused.TryGetValue(candidate.ChunkId, out var existing))
            {
                fused[candidate.ChunkId] = existing with
                {
                    FtsScore = existing.FtsScore ?? candidate.FtsScore,
                    RrfScore = existing.RrfScore + contribution
                };
            }
            else
            {
                fused[candidate.ChunkId] = candidate with
                {
                    RrfScore = contribution
                };
            }
        }

        var ordered = fused.Values
            .OrderByDescending(c => c.RrfScore)
            .ThenByDescending(c => c.VectorScore ?? double.NegativeInfinity)
            .ThenByDescending(c => c.FtsScore ?? double.NegativeInfinity)
            .ThenBy(c => c.ChunkId);

        if (topK.HasValue && topK.Value >= 0)
            return ordered.Take(topK.Value).ToArray();

        return ordered.ToArray();
    }
}

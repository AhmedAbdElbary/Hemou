using Hemou.Application.Retrieval;
using Hemou.Domain.Retrieval;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval.Reranking;

public sealed class OnnxCrossEncoderReranker : IReranker, IDisposable
{
    private readonly ICrossEncoderScorer _scorer;
    private readonly IOptions<RerankerOptions> _options;
    private readonly ILogger<OnnxCrossEncoderReranker> _logger;
    private readonly SemaphoreSlim _concurrencyGate;

    public OnnxCrossEncoderReranker(
        ICrossEncoderScorer scorer,
        IOptions<RerankerOptions> options,
        ILogger<OnnxCrossEncoderReranker> logger)
    {
        _scorer = scorer;
        _options = options;
        _logger = logger;
        _concurrencyGate = new SemaphoreSlim(Math.Max(1, options.Value.MaxConcurrency));
    }

    public async Task<RerankOutcome> RerankAsync(
        string query,
        IReadOnlyList<RetrievalCandidate> candidates,
        int topN,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        var opts = _options.Value;
        var effectiveTopN = topN > 0 ? topN : opts.TopN;

        if (!opts.Enabled || candidates.Count == 0 || string.IsNullOrWhiteSpace(query))
            return new RerankOutcome(candidates.Take(effectiveTopN).ToArray(), Reranked: false, TimedOut: false);

        var rerankCount = Math.Min(candidates.Count, opts.MaxCandidates);
        var toRerank = candidates.Take(rerankCount).ToArray();
        var docs = toRerank.Select(c => c.Content).ToArray();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(opts.TimeoutSeconds));

        var acquired = false;
        var handedOffToContinuation = false;
        Task<float[]>? scoringTask = null;
        try
        {
            await _concurrencyGate.WaitAsync(timeoutCts.Token);
            acquired = true;

            scoringTask = Task.Run(
                () => _scorer.ScoreAsync(query, docs, opts.MaxSequenceLength, timeoutCts.Token),
                CancellationToken.None);
            var scores = await scoringTask.WaitAsync(timeoutCts.Token);

            var scored = new List<(RetrievalCandidate Candidate, int OriginalIndex)>(rerankCount);
            for (var i = 0; i < rerankCount; i++)
            {
                var updated = toRerank[i] with { RerankerScore = scores[i] };
                scored.Add((updated, i));
            }

            var reordered = scored
                .OrderByDescending(x => x.Candidate.RerankerScore ?? double.NegativeInfinity)
                .ThenBy(x => x.OriginalIndex)
                .Select(x => x.Candidate)
                .ToList();

            if (effectiveTopN > rerankCount && candidates.Count > rerankCount)
                reordered.AddRange(candidates.Skip(rerankCount));

            return new RerankOutcome(reordered.Take(effectiveTopN).ToArray(), Reranked: true, TimedOut: false);
        }
        catch (OperationCanceledException)
        {
            if (acquired && scoringTask is not null && !scoringTask.IsCompleted)
            {
                handedOffToContinuation = true;
                _ = scoringTask.ContinueWith(
                    _ => _concurrencyGate.Release(),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }

            if (cancellationToken.IsCancellationRequested)
                throw;

            _logger.LogWarning(
                "ONNX cross-encoder reranking timed out after {TimeoutSeconds}s for {CandidateCount} candidates; falling back to RRF order.",
                opts.TimeoutSeconds,
                rerankCount);
            return new RerankOutcome(candidates.Take(effectiveTopN).ToArray(), Reranked: false, TimedOut: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(
                ex,
                "ONNX cross-encoder reranking failed; falling back to RRF order.");
            return new RerankOutcome(candidates.Take(effectiveTopN).ToArray(), Reranked: false, TimedOut: false);
        }
        finally
        {
            if (acquired && !handedOffToContinuation)
                _concurrencyGate.Release();
        }
    }

    public void Dispose()
    {
        _concurrencyGate.Dispose();
    }
}

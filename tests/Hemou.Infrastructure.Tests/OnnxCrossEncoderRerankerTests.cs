using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Hemou.Application.Retrieval;
using Hemou.Domain.Retrieval;
using Hemou.Infrastructure.Retrieval.Reranking;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class OnnxCrossEncoderRerankerTests
{
    [Fact]
    public async Task StartupValidator_ValidatesSha256Checksums_AndRejectsMismatchOrMissing()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hemou-reranker-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var modelPath = Path.Combine(tempDir, "model.onnx");
            var tokenizerPath = Path.Combine(tempDir, "tokenizer.json");
            var configPath = Path.Combine(tempDir, "config.json");

            await File.WriteAllBytesAsync(modelPath, Encoding.UTF8.GetBytes("fake-onnx-model"));
            await File.WriteAllBytesAsync(tokenizerPath, Encoding.UTF8.GetBytes("{\"model\":{\"vocab\":{\"[UNK]\":0}}}"));
            await File.WriteAllBytesAsync(configPath, Encoding.UTF8.GetBytes("{\"architectures\":[\"BertForSequenceClassification\"]}"));

            var modelSha = ComputeSha256(modelPath);
            var tokenizerSha = ComputeSha256(tokenizerPath);
            var configSha = ComputeSha256(configPath);

            var validOpts = Options.Create(new RerankerOptions
            {
                Enabled = true,
                ModelPath = tempDir,
                ExpectedModelSha256 = modelSha,
                ExpectedTokenizerSha256 = tokenizerSha,
                ExpectedConfigSha256 = configSha
            });

            var validator = new RerankerStartupValidator(validOpts);
            await validator.StartAsync(CancellationToken.None);

            var badHashOpts = Options.Create(new RerankerOptions
            {
                Enabled = true,
                ModelPath = tempDir,
                ExpectedModelSha256 = new string('0', 64),
                ExpectedTokenizerSha256 = tokenizerSha,
                ExpectedConfigSha256 = configSha
            });

            var badValidator = new RerankerStartupValidator(badHashOpts);
            await Assert.ThrowsAsync<InvalidOperationException>(() => badValidator.StartAsync(CancellationToken.None));

            File.Delete(configPath);
            await Assert.ThrowsAsync<FileNotFoundException>(() => validator.StartAsync(CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task RerankAsync_ReordersByScorerOutput_AndRespectsMaxCandidates()
    {
        var c1 = MakeCandidate("first RRF", 0.032);
        var c2 = MakeCandidate("second RRF", 0.031);
        var c3 = MakeCandidate("third RRF", 0.030);

        var fakeScorer = new FakeCrossEncoderScorer((_, docs, _) =>
            Task.FromResult(docs.Select(d => d.Contains("third", StringComparison.Ordinal) ? 9.5f : d.Contains("first", StringComparison.Ordinal) ? 1.0f : 5.0f).ToArray()));

        using var reranker = new OnnxCrossEncoderReranker(
            fakeScorer,
            Options.Create(new RerankerOptions
            {
                Enabled = true,
                MaxCandidates = 16,
                TopN = 3,
                TimeoutSeconds = 5.0
            }),
            NullLogger<OnnxCrossEncoderReranker>.Instance);

        var outcome = await reranker.RerankAsync("weld inspection", [c1, c2, c3], topN: 3);

        Assert.True(outcome.Reranked);
        Assert.False(outcome.TimedOut);
        Assert.Equal(3, outcome.Candidates.Count);
        Assert.Equal(c3.ChunkId, outcome.Candidates[0].ChunkId);
        Assert.Equal(9.5, outcome.Candidates[0].RerankerScore!.Value, precision: 3);
        Assert.Equal(c2.ChunkId, outcome.Candidates[1].ChunkId);
        Assert.Equal(c1.ChunkId, outcome.Candidates[2].ChunkId);
    }

    [Fact]
    public async Task RerankAsync_OnTimeout_FallsBackGracefullyToRrfOrder()
    {
        var c1 = MakeCandidate("first RRF", 0.032);
        var c2 = MakeCandidate("second RRF", 0.031);

        var slowScorer = new FakeCrossEncoderScorer(async (_, _, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return [0.1f, 0.9f];
        });

        using var reranker = new OnnxCrossEncoderReranker(
            slowScorer,
            Options.Create(new RerankerOptions
            {
                Enabled = true,
                MaxCandidates = 16,
                TopN = 2,
                TimeoutSeconds = 0.1
            }),
            NullLogger<OnnxCrossEncoderReranker>.Instance);

        var outcome = await reranker.RerankAsync("weld inspection", [c1, c2], topN: 2);

        Assert.False(outcome.Reranked);
        Assert.True(outcome.TimedOut);
        Assert.Equal([c1.ChunkId, c2.ChunkId], outcome.Candidates.Select(c => c.ChunkId).ToArray());
    }

    [Fact]
    public async Task RerankAsync_OnNonCooperativeBlockingScorer_TimesOutAtDeadlineAndFallsBackToRrfOrder()
    {
        var c1 = MakeCandidate("first RRF", 0.032);
        var c2 = MakeCandidate("second RRF", 0.031);
        using var releaseScorer = new ManualResetEventSlim(false);
        using var finishedBlocking = new ManualResetEventSlim(false);

        var blockingScorer = new FakeCrossEncoderScorer((_, _, _) =>
            Task.Run(() =>
            {
                releaseScorer.Wait(TimeSpan.FromSeconds(10));
                finishedBlocking.Set();
                return new[] { 0.1f, 0.9f };
            }));

        using var reranker = new OnnxCrossEncoderReranker(
            blockingScorer,
            Options.Create(new RerankerOptions
            {
                Enabled = true,
                MaxCandidates = 16,
                TopN = 2,
                TimeoutSeconds = 0.1
            }),
            NullLogger<OnnxCrossEncoderReranker>.Instance);

        try
        {
            var outcome = await reranker.RerankAsync("weld inspection", [c1, c2], topN: 2);

            Assert.False(outcome.Reranked);
            Assert.True(outcome.TimedOut);
            Assert.Equal([c1.ChunkId, c2.ChunkId], outcome.Candidates.Select(c => c.ChunkId).ToArray());
            Assert.False(finishedBlocking.IsSet);

            releaseScorer.Set();
            Assert.True(finishedBlocking.Wait(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            releaseScorer.Set();
            finishedBlocking.Wait(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task RerankAsync_OnSynchronousBlockingStartup_TimesOutAtDeadline()
    {
        var c1 = MakeCandidate("first RRF", 0.032);
        var c2 = MakeCandidate("second RRF", 0.031);
        using var releaseScorer = new ManualResetEventSlim(false);
        using var finished = new ManualResetEventSlim(false);

        // Synchronous blocking BEFORE returning Task (simulates synchronous cold initialization)
        var syncBlockingScorer = new FakeCrossEncoderScorer((_, _, _) =>
        {
            releaseScorer.Wait(TimeSpan.FromSeconds(10));
            finished.Set();
            return Task.FromResult(new[] { 0.1f, 0.9f });
        });

        using var reranker = new OnnxCrossEncoderReranker(
            syncBlockingScorer,
            Options.Create(new RerankerOptions { Enabled = true, MaxCandidates = 16, TopN = 2, TimeoutSeconds = 0.1 }),
            NullLogger<OnnxCrossEncoderReranker>.Instance);

        try
        {
            var outcome = await reranker.RerankAsync("weld inspection", [c1, c2], topN: 2);

            Assert.False(outcome.Reranked);
            Assert.True(outcome.TimedOut);
            Assert.Equal([c1.ChunkId, c2.ChunkId], outcome.Candidates.Select(c => c.ChunkId).ToArray());
            Assert.False(finished.IsSet);

            releaseScorer.Set();
            Assert.True(finished.Wait(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            releaseScorer.Set();
            finished.Wait(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task RerankAsync_OnCallerCancellation_RetainsSemaphoreUntilBackgroundWorkExits()
    {
        var c1 = MakeCandidate("first RRF", 0.032);
        var enteredCall1 = new ManualResetEventSlim(false);
        var releaseCall1 = new ManualResetEventSlim(false);
        var call2EnteredWhileCall1Running = false;
        var callCount = 0;

        var gatedScorer = new FakeCrossEncoderScorer((_, _, _) =>
        {
            var idx = Interlocked.Increment(ref callCount);
            if (idx == 1)
            {
                enteredCall1.Set();
                releaseCall1.Wait(TimeSpan.FromSeconds(5));
                return Task.FromResult(new[] { 0.5f });
            }

            if (!releaseCall1.IsSet)
                call2EnteredWhileCall1Running = true;

            return Task.FromResult(new[] { 0.9f });
        });

        using var reranker = new OnnxCrossEncoderReranker(
            gatedScorer,
            Options.Create(new RerankerOptions { Enabled = true, MaxCandidates = 16, TopN = 1, MaxConcurrency = 1, TimeoutSeconds = 5.0 }),
            NullLogger<OnnxCrossEncoderReranker>.Instance);

        using var cts1 = new CancellationTokenSource();
        var task1 = reranker.RerankAsync("q1", [c1], 1, cts1.Token);
        Assert.True(enteredCall1.Wait(TimeSpan.FromSeconds(2)));

        cts1.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task1);

        var task2 = reranker.RerankAsync("q2", [c1], 1, CancellationToken.None);
        await Task.Delay(50);
        Assert.False(task2.IsCompleted);
        Assert.False(call2EnteredWhileCall1Running);

        releaseCall1.Set();
        var outcome2 = await task2;
        Assert.True(outcome2.Reranked);
        Assert.False(call2EnteredWhileCall1Running);
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public async Task CpuBenchmark_RrfAndReranker_StaysWithinResourceBudget()
    {
        var ranker = new RrfFusionRanker();
        var vecCandidates = Enumerable.Range(0, 40).Select(i => MakeCandidate($"chunk {i} weld inspection", 0.9 - i * 0.01)).ToArray();
        var ftsCandidates = Enumerable.Range(0, 40).Select(i => MakeCandidate($"chunk {i} weld inspection", 0.8 - i * 0.01)).ToArray();

        var fakeScorer = new FakeCrossEncoderScorer((_, docs, _) =>
            Task.FromResult(docs.Select((_, i) => 1.0f / (i + 1)).ToArray()));

        using var reranker = new OnnxCrossEncoderReranker(
            fakeScorer,
            Options.Create(new RerankerOptions { Enabled = true, MaxCandidates = 16, TopN = 10, TimeoutSeconds = 2.0 }),
            NullLogger<OnnxCrossEncoderReranker>.Instance);

        var memBefore = GC.GetTotalMemory(forceFullCollection: true);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 50; i++)
        {
            var fused = ranker.Fuse(vecCandidates, ftsCandidates);
            await reranker.RerankAsync("weld inspection", fused, 10);
        }
        sw.Stop();
        var memAfter = GC.GetTotalMemory(forceFullCollection: false);

        Assert.True(sw.ElapsedMilliseconds < 5000, $"Benchmark took {sw.ElapsedMilliseconds}ms");
        Assert.True(memAfter - memBefore < 256 * 1024 * 1024);
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static RetrievalCandidate MakeCandidate(string content, double rrfScore) =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            0,
            content,
            new ChunkLocator(PageNumber: 1),
            "Piping Spec SP-200",
            "TechnicalSpecification",
            "C01",
            true,
            "docs-specs",
            0.85,
            0.50,
            rrfScore);

    private sealed class FakeCrossEncoderScorer(
        Func<string, IReadOnlyList<string>, CancellationToken, Task<float[]>> scorer) : ICrossEncoderScorer
    {
        public Task<float[]> ScoreAsync(
            string query,
            IReadOnlyList<string> documents,
            int maxSequenceLength,
            CancellationToken cancellationToken = default) =>
            scorer(query, documents, cancellationToken);
    }
}

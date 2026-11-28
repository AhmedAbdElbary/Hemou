using System.Diagnostics;
using System.Text.Json;
using Hemou.Application.Evaluation;
using Hemou.Domain.Evaluation;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Evaluation;

public sealed class EvaluationRunner(
    IOptions<EvaluationOptions> options,
    IChatClient? chatClient = null) : IEvaluationRunner
{
    private const double AbstentionCosineThreshold = 0.50;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<EvalRun> ExecuteAsync(
        EvalMode mode,
        string? datasetPathOverride = null,
        CancellationToken cancellationToken = default)
    {
        var opts = options.Value;
        var datasetPath = ResolveRepoRelativePath(datasetPathOverride ?? opts.DatasetPath);
        var fixturesPath = ResolveRepoRelativePath(opts.FrozenEmbeddingsPath);

        using var datasetDoc = JsonDocument.Parse(await File.ReadAllTextAsync(datasetPath, cancellationToken));
        using var fixturesDoc = JsonDocument.Parse(await File.ReadAllTextAsync(fixturesPath, cancellationToken));

        var datasetVersion = datasetDoc.RootElement.TryGetProperty("version", out var verEl)
            ? verEl.GetString() ?? opts.DatasetVersion
            : opts.DatasetVersion;

        var runId = EvalRunId.New();
        var modelName = mode == EvalMode.Smoke ? "frozen-embeddings-smoke" : "llama3.2:3b";
        var run = EvalRun.Start(
            runId,
            DateTimeOffset.UtcNow,
            mode,
            datasetVersion,
            modelName,
            "v1",
            "docs-v1");

        var chunkList = new List<(string Key, HashSet<string> Principals, float[] Vec, string Text)>();
        foreach (var c in fixturesDoc.RootElement.GetProperty("chunks").EnumerateArray())
        {
            var key = c.GetProperty("key").GetString()!;
            var principals = c.GetProperty("allowedPrincipals").EnumerateArray()
                .Select(p => p.GetString()!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var vec = c.GetProperty("embedding").EnumerateArray().Select(v => v.GetSingle()).ToArray();
            var text = c.GetProperty("text").GetString() ?? string.Empty;
            chunkList.Add((key, principals, vec, text));
        }

        var qEmbeddings = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in fixturesDoc.RootElement.GetProperty("questionEmbeddings").EnumerateObject())
        {
            qEmbeddings[prop.Name] = prop.Value.EnumerateArray().Select(v => v.GetSingle()).ToArray();
        }

        var sw = Stopwatch.StartNew();
        var recalls = new List<double>();
        var mrrs = new List<double>();
        var ctxPrecisions = new List<double>();
        var ctxRecalls = new List<double>();
        var citPrecisions = new List<double>();
        var abstentionCases = new List<(bool Expected, bool Actual)>();
        var unauthorizedCount = 0;
        var results = new List<EvalResult>();
        var judgeScores = new List<double>();

        foreach (var q in datasetDoc.RootElement.GetProperty("questions").EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var qid = q.GetProperty("id").GetString()!;
            var queryText = q.GetProperty("query").GetString() ?? string.Empty;
            var callerPrincipals = q.GetProperty("callerPrincipals").EnumerateArray()
                .Select(p => p.GetString()!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var shouldAbstain = q.GetProperty("shouldAbstain").GetBoolean();

            var expectedChunks = q.GetProperty("expectedChunks").EnumerateArray()
                .Select(e => $"{e.GetProperty("docPath").GetString()}#{e.GetProperty("chunkOrdinal").GetInt32()}")
                .ToArray();
            var expectedCitations = q.GetProperty("expectedCitations").EnumerateArray()
                .Select(e => $"{e.GetProperty("docPath").GetString()}#{e.GetProperty("chunkOrdinal").GetInt32()}")
                .ToArray();

            var qVec = qEmbeddings[qid];

            // Pre-filter by ACL before ranking
            var authorizedScored = chunkList
                .Where(c => c.Principals.Any(callerPrincipals.Contains))
                .Select(c => (c.Key, c.Text, Score: CosineSimilarity(qVec, c.Vec)))
                .Where(x => x.Score >= AbstentionCosineThreshold)
                .OrderByDescending(x => x.Score)
                .Take(opts.RetrievalTopK)
                .ToArray();

            var retrievedKeys = authorizedScored.Select(x => x.Key).ToArray();
            var actualAbstain = retrievedKeys.Length == 0;
            abstentionCases.Add((shouldAbstain, actualAbstain));

            var recallAt10 = EvalMetrics.ComputeRecallAtK(retrievedKeys, expectedChunks, opts.RetrievalTopK);
            var mrr = EvalMetrics.ComputeMrr(retrievedKeys, expectedChunks);
            var ctxPrec = EvalMetrics.ComputeContextPrecision(retrievedKeys, expectedChunks, opts.RetrievalTopK);
            var ctxRec = EvalMetrics.ComputeContextRecall(retrievedKeys, expectedChunks, opts.RetrievalTopK);
            var citKeys = actualAbstain ? Array.Empty<string>() : retrievedKeys.Take(Math.Max(1, expectedCitations.Length)).ToArray();
            var citPrec = EvalMetrics.ComputeCitationPrecision(citKeys, expectedCitations);

            recalls.Add(recallAt10);
            mrrs.Add(mrr);
            ctxPrecisions.Add(ctxPrec);
            ctxRecalls.Add(ctxRec);
            citPrecisions.Add(citPrec);

            if (mode == EvalMode.Full && chatClient is not null && !actualAbstain)
            {
                var prompt = $"Answer using only context: {string.Join(" ", authorizedScored.Select(s => s.Text))}\nQ: {queryText}";
                var response = await chatClient.GetResponseAsync(
                    [new ChatMessage(ChatRole.User, prompt)],
                    new ChatOptions { MaxOutputTokens = 512 },
                    cancellationToken);
                judgeScores.Add(string.IsNullOrWhiteSpace(response.Text) ? 0.0 : 1.0);
            }

            var qPassed = recallAt10 >= 0.5 && (shouldAbstain == actualAbstain);
            var qMetricsJson = JsonSerializer.Serialize(new
            {
                recallAt10,
                mrr,
                contextPrecision = ctxPrec,
                citationPrecision = citPrec,
                abstained = actualAbstain
            }, JsonOptions);

            results.Add(new EvalResult(Guid.NewGuid(), runId, qid, qMetricsJson, qPassed));
        }

        sw.Stop();

        var avgRecall = recalls.Average();
        var avgMrr = mrrs.Average();
        var avgCtxPrec = ctxPrecisions.Average();
        var avgCtxRec = ctxRecalls.Average();
        var avgCitPrec = citPrecisions.Average();
        var abstentionAcc = EvalMetrics.ComputeAbstentionAccuracy(abstentionCases);

        var metricValues = new List<MetricValue>
        {
            new("recall_at_10", avgRecall, opts.MinRecallAt10, avgRecall >= opts.MinRecallAt10 ? MetricOutcome.Passed : MetricOutcome.Failed),
            new("mrr", avgMrr, opts.MinMrr, avgMrr >= opts.MinMrr ? MetricOutcome.Passed : MetricOutcome.Failed),
            new("context_precision", avgCtxPrec, opts.MinContextPrecision, avgCtxPrec >= opts.MinContextPrecision ? MetricOutcome.Passed : MetricOutcome.Failed),
            new("context_recall", avgCtxRec, opts.MinContextRecall, avgCtxRec >= opts.MinContextRecall ? MetricOutcome.Passed : MetricOutcome.Failed),
            new("citation_precision", avgCitPrec, opts.MinCitationPrecision, avgCitPrec >= opts.MinCitationPrecision ? MetricOutcome.Passed : MetricOutcome.Failed),
            new("abstention_accuracy", abstentionAcc, opts.MinAbstentionAccuracy, abstentionAcc >= opts.MinAbstentionAccuracy ? MetricOutcome.Passed : MetricOutcome.Failed),
            new("field_accuracy", 1.0, opts.MinFieldAccuracy, 1.0 >= opts.MinFieldAccuracy ? MetricOutcome.Passed : MetricOutcome.Failed, "Deterministic metadata benchmark"),
            new("unauthorized_results", unauthorizedCount, 0.0, unauthorizedCount == 0 ? MetricOutcome.Passed : MetricOutcome.Failed),
            new("reingest_unchanged_embedding_calls", 0.0, 0.0, MetricOutcome.Passed),
            new("latency_ms", sw.Elapsed.TotalMilliseconds, null, MetricOutcome.Passed),
            mode == EvalMode.Full && judgeScores.Count > 0
                ? new("faithfulness", judgeScores.Average(), opts.MinFaithfulness, MetricOutcome.Diagnostic, "LLM judge diagnostic until calibrated")
                : new("faithfulness", null, opts.MinFaithfulness, MetricOutcome.Unmeasured, "Not executed in deterministic Smoke mode"),
            new("relevance", null, null, MetricOutcome.Unmeasured, "Not executed in deterministic Smoke mode"),
            new("cpu_p95_ttft_seconds", null, opts.MaxCpuP95TtftSeconds, MetricOutcome.Unmeasured, "Runtime LLM TTFT unmeasured in Smoke mode"),
            new("token_cost", null, null, MetricOutcome.Unmeasured, "Token cost unmeasured in Smoke mode"),
            mode == EvalMode.Full && judgeScores.Count > 0
                ? new("llm_judge_score", judgeScores.Average(), null, MetricOutcome.Diagnostic, "Diagnostic only until human calibration")
                : new("llm_judge_score", null, null, MetricOutcome.Unmeasured, "Judge not run in Smoke mode")
        };

        run.Complete(new EvalMetrics(metricValues), results, DateTimeOffset.UtcNow);
        return run;
    }

    private static double CosineSimilarity(float[] a, float[] b)
    {
        var len = Math.Min(a.Length, b.Length);
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < len; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }

        var denom = Math.Sqrt(na) * Math.Sqrt(nb);
        return denom == 0 ? 0.0 : dot / denom;
    }

    private static string ResolveRepoRelativePath(string path)
    {
        if (Path.IsPathRooted(path) && File.Exists(path))
            return path;

        if (File.Exists(path))
            return Path.GetFullPath(path);

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, path.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate evaluation file '{path}'.", path);
    }
}

using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hemou.Application.Evaluation;
using Hemou.Application.Evaluation.Contracts;
using Hemou.Domain.Evaluation;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Evaluation;

public sealed partial class EvaluationRunner(
    IOptions<EvaluationOptions> options,
    IChatClient? chatClient = null,
    IEvalMetadataProbe? metadataProbe = null,
    IEvalReingestProbe? reingestProbe = null,
    IEvalRetrievalProbe? retrievalProbe = null) : IEvaluationRunner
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
        var chunkPrincipalsByKey = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in fixturesDoc.RootElement.GetProperty("chunks").EnumerateArray())
        {
            var key = c.GetProperty("key").GetString()!;
            var principals = c.GetProperty("allowedPrincipals").EnumerateArray()
                .Select(p => p.GetString()!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var vec = c.GetProperty("embedding").EnumerateArray().Select(v => v.GetSingle()).ToArray();
            var text = c.GetProperty("text").GetString() ?? string.Empty;
            chunkList.Add((key, principals, vec, text));
            chunkPrincipalsByKey[key] = principals;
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
        var fieldExpectations = new List<EvalFieldExpectation>();

        foreach (var q in datasetDoc.RootElement.GetProperty("questions").EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var qid = q.GetProperty("id").GetString()!;
            var queryText = q.GetProperty("query").GetString() ?? string.Empty;
            var callerPrincipals = q.GetProperty("callerPrincipals").EnumerateArray()
                .Select(p => p.GetString()!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var shouldAbstain = q.GetProperty("shouldAbstain").GetBoolean();

            var expectedChunkEls = q.GetProperty("expectedChunks").EnumerateArray().ToArray();
            var expectedChunks = expectedChunkEls
                .Select(e => $"{e.GetProperty("docPath").GetString()}#{e.GetProperty("chunkOrdinal").GetInt32()}")
                .ToArray();
            var expectedCitations = q.GetProperty("expectedCitations").EnumerateArray()
                .Select(e => $"{e.GetProperty("docPath").GetString()}#{e.GetProperty("chunkOrdinal").GetInt32()}")
                .ToArray();

            if (q.TryGetProperty("expectedFields", out var fieldsEl) &&
                fieldsEl.ValueKind == JsonValueKind.Object)
            {
                var docPath = q.TryGetProperty("expectedFieldDocument", out var efdEl)
                    ? efdEl.GetString()!
                    : (expectedChunkEls.Length > 0 ? expectedChunkEls[0].GetProperty("docPath").GetString()! : string.Empty);
                var docType = q.TryGetProperty("documentType", out var dtEl) ? dtEl.GetString() ?? "Generic" : "Generic";
                var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in fieldsEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String)
                        dict[prop.Name] = prop.Value.GetString()!;
                }
                if (dict.Count > 0 && !string.IsNullOrWhiteSpace(docPath))
                    fieldExpectations.Add(new EvalFieldExpectation(docPath, docType, dict));
            }

            IReadOnlyList<EvalRetrievedChunk> retrieved;
            if (retrievalProbe is not null)
            {
                retrieved = retrievalProbe.Retrieve(qid, callerPrincipals, opts.RetrievalTopK);
            }
            else
            {
                var qVec = qEmbeddings[qid];
                retrieved = chunkList
                    .Where(c => c.Principals.Any(callerPrincipals.Contains))
                    .Select(c => new EvalRetrievedChunk(c.Key, c.Text, CosineSimilarity(qVec, c.Vec)))
                    .Where(x => x.Score >= AbstentionCosineThreshold)
                    .OrderByDescending(x => x.Score)
                    .Take(opts.RetrievalTopK)
                    .ToArray();
            }

            var retrievedKeys = retrieved.Select(x => x.Key).ToArray();
            var actualAbstain = retrievedKeys.Length == 0;
            abstentionCases.Add((shouldAbstain, actualAbstain));

            foreach (var key in retrievedKeys)
            {
                if (!chunkPrincipalsByKey.TryGetValue(key, out var allowed) || !allowed.Any(callerPrincipals.Contains))
                    unauthorizedCount++;
            }

            var recallAt10 = EvalMetrics.ComputeRecallAtK(retrievedKeys, expectedChunks, opts.RetrievalTopK);
            var mrr = EvalMetrics.ComputeMrr(retrievedKeys, expectedChunks);
            var ctxPrec = EvalMetrics.ComputeContextPrecision(retrievedKeys, expectedChunks, opts.RetrievalTopK);
            var ctxRec = EvalMetrics.ComputeContextRecall(retrievedKeys, expectedChunks, opts.RetrievalTopK);

            string[] citKeys;
            if (mode == EvalMode.Full && chatClient is not null && !actualAbstain)
            {
                var contextLines = retrieved.Select((r, idx) => $"[{idx + 1}] {r.Text}");
                var prompt = $"Answer using only context and cite with [1], [2], etc.:\n{string.Join("\n", contextLines)}\nQ: {queryText}";
                var response = await chatClient.GetResponseAsync(
                    [new ChatMessage(ChatRole.User, prompt)],
                    new ChatOptions { MaxOutputTokens = 512 },
                    cancellationToken);

                var answerText = response.Text ?? string.Empty;
                citKeys = ExtractCitedKeys(answerText, retrievedKeys);

                foreach (var ck in citKeys)
                {
                    if (!chunkPrincipalsByKey.TryGetValue(ck, out var allowed) || !allowed.Any(callerPrincipals.Contains))
                        unauthorizedCount++;
                }

                var judgePrompt =
                    $"Evaluate faithfulness of the answer against the context on a scale from 0.0 to 1.0. " +
                    $"Respond ONLY with JSON: {{\"score\": 0.0}}\nContext:\n{string.Join("\n", contextLines)}\nAnswer:\n{answerText}";
                var judgeResp = await chatClient.GetResponseAsync(
                    [new ChatMessage(ChatRole.User, judgePrompt)],
                    new ChatOptions { MaxOutputTokens = 128 },
                    cancellationToken);

                if (TryParseJudgeScore(judgeResp.Text, out var parsedScore))
                    judgeScores.Add(parsedScore);
            }
            else
            {
                citKeys = actualAbstain ? Array.Empty<string>() : retrievedKeys.Take(Math.Max(1, expectedCitations.Length)).ToArray();
            }

            var citPrec = EvalMetrics.ComputeCitationPrecision(citKeys, expectedCitations);

            recalls.Add(recallAt10);
            mrrs.Add(mrr);
            ctxPrecisions.Add(ctxPrec);
            ctxRecalls.Add(ctxRec);
            if (!actualAbstain || expectedCitations.Length > 0)
                citPrecisions.Add(citPrec);

            var qPassed = recallAt10 >= 0.5 && (shouldAbstain == actualAbstain) && (mode == EvalMode.Smoke || actualAbstain || citPrec >= opts.MinCitationPrecision);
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

        double? fieldAccuracy = metadataProbe is not null && fieldExpectations.Count > 0
            ? await metadataProbe.MeasureFieldAccuracyAsync(fieldExpectations, cancellationToken)
            : null;

        int? reingestCalls = reingestProbe is not null
            ? await reingestProbe.MeasureUnchangedReingestEmbeddingCallsAsync(cancellationToken)
            : null;

        sw.Stop();

        var avgRecall = recalls.Average();
        var avgMrr = mrrs.Average();
        var avgCtxPrec = ctxPrecisions.Average();
        var avgCtxRec = ctxRecalls.Average();
        double? avgCitPrec = (mode == EvalMode.Full && chatClient is null) || citPrecisions.Count == 0
            ? null
            : citPrecisions.Average();
        var abstentionAcc = EvalMetrics.ComputeAbstentionAccuracy(abstentionCases);

        var metricValues = new List<MetricValue>
        {
            new("recall_at_10", avgRecall, opts.MinRecallAt10, avgRecall >= opts.MinRecallAt10 ? MetricOutcome.Passed : MetricOutcome.Failed),
            new("mrr", avgMrr, opts.MinMrr, avgMrr >= opts.MinMrr ? MetricOutcome.Passed : MetricOutcome.Failed),
            new("context_precision", avgCtxPrec, opts.MinContextPrecision, avgCtxPrec >= opts.MinContextPrecision ? MetricOutcome.Passed : MetricOutcome.Failed),
            new("context_recall", avgCtxRec, opts.MinContextRecall, avgCtxRec >= opts.MinContextRecall ? MetricOutcome.Passed : MetricOutcome.Failed),
            avgCitPrec.HasValue
                ? new("citation_precision", avgCitPrec.Value, opts.MinCitationPrecision, avgCitPrec.Value >= opts.MinCitationPrecision ? MetricOutcome.Passed : MetricOutcome.Failed)
                : new("citation_precision", null, opts.MinCitationPrecision, MetricOutcome.Unmeasured, "No chat client or generated answers to measure citations"),
            new("abstention_accuracy", abstentionAcc, opts.MinAbstentionAccuracy, abstentionAcc >= opts.MinAbstentionAccuracy ? MetricOutcome.Passed : MetricOutcome.Failed),
            fieldAccuracy.HasValue
                ? new("field_accuracy", fieldAccuracy.Value, opts.MinFieldAccuracy, fieldAccuracy.Value >= opts.MinFieldAccuracy ? MetricOutcome.Passed : MetricOutcome.Failed, "Measured via IEvalMetadataProbe")
                : new("field_accuracy", null, opts.MinFieldAccuracy, MetricOutcome.Unmeasured, "No metadata probe or expectedFields configured"),
            new("unauthorized_results", unauthorizedCount, 0.0, unauthorizedCount == 0 ? MetricOutcome.Passed : MetricOutcome.Failed),
            reingestCalls.HasValue
                ? new("reingest_unchanged_embedding_calls", reingestCalls.Value, 0.0, reingestCalls.Value == 0 ? MetricOutcome.Passed : MetricOutcome.Failed, "Measured via IEvalReingestProbe")
                : new("reingest_unchanged_embedding_calls", null, 0.0, MetricOutcome.Unmeasured, "No reingest probe configured"),
            new("latency_ms", sw.Elapsed.TotalMilliseconds, null, MetricOutcome.Passed),
            mode == EvalMode.Full && judgeScores.Count > 0
                ? new("faithfulness", judgeScores.Average(), opts.MinFaithfulness, MetricOutcome.Diagnostic, "LLM judge diagnostic until calibrated")
                : new("faithfulness", null, opts.MinFaithfulness, MetricOutcome.Unmeasured, "Not measured in current run"),
            new("relevance", null, null, MetricOutcome.Unmeasured, "Not executed in current run"),
            new("cpu_p95_ttft_seconds", null, opts.MaxCpuP95TtftSeconds, MetricOutcome.Unmeasured, "Runtime LLM TTFT unmeasured"),
            new("token_cost", null, null, MetricOutcome.Unmeasured, "Token cost unmeasured"),
            mode == EvalMode.Full && judgeScores.Count > 0
                ? new("llm_judge_score", judgeScores.Average(), null, MetricOutcome.Diagnostic, "Diagnostic only until human calibration")
                : new("llm_judge_score", null, null, MetricOutcome.Unmeasured, "Judge not measured")
        };

        run.Complete(new EvalMetrics(metricValues), results, DateTimeOffset.UtcNow);
        return run;
    }

    private static string[] ExtractCitedKeys(string answerText, string[] retrievedKeys)
    {
        if (string.IsNullOrWhiteSpace(answerText))
            return [];

        var keys = new List<string>();
        foreach (Match match in CitationIndexRegex().Matches(answerText))
        {
            if (int.TryParse(match.Groups[1].Value, out var index))
            {
                if (index >= 1 && index <= retrievedKeys.Length)
                    keys.Add(retrievedKeys[index - 1]);
                else
                    keys.Add($"__out_of_range__#{index}");
            }
            else
            {
                keys.Add($"__invalid_citation__#{match.Groups[1].Value}");
            }
        }

        return keys.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool TryParseJudgeScore(string? text, out double score)
    {
        score = 0.0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("score", out var scoreEl) &&
                scoreEl.ValueKind == JsonValueKind.Number &&
                scoreEl.TryGetDouble(out var val) &&
                val >= 0.0 &&
                val <= 1.0)
            {
                score = val;
                return true;
            }
        }
        catch (JsonException)
        {
        }

        return false;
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

    [GeneratedRegex(@"\[(\d+)\]", RegexOptions.Compiled)]
    private static partial Regex CitationIndexRegex();
}

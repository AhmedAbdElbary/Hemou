namespace Hemou.Domain.Evaluation;

public sealed record EvalMetrics(IReadOnlyList<MetricValue> Metrics)
{
    public MetricValue? Find(string name) =>
        Metrics.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    public static double ComputeRecallAtK(
        IReadOnlyList<string> retrievedKeys,
        IReadOnlyList<string> expectedKeys,
        int k)
    {
        if (expectedKeys.Count == 0)
            return 1.0;

        var topK = retrievedKeys.Take(k).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hits = expectedKeys.Count(topK.Contains);
        return (double)hits / expectedKeys.Count;
    }

    public static double ComputeMrr(
        IReadOnlyList<string> retrievedKeys,
        IReadOnlyList<string> expectedKeys)
    {
        if (expectedKeys.Count == 0)
            return 1.0;

        var expectedSet = expectedKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < retrievedKeys.Count; i++)
        {
            if (expectedSet.Contains(retrievedKeys[i]))
                return 1.0 / (i + 1);
        }

        return 0.0;
    }

    public static double ComputeContextPrecision(
        IReadOnlyList<string> retrievedKeys,
        IReadOnlyList<string> expectedKeys,
        int k)
    {
        var topK = retrievedKeys.Take(k).ToArray();
        if (topK.Length == 0)
            return expectedKeys.Count == 0 ? 1.0 : 0.0;

        var expectedSet = expectedKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var relevant = topK.Count(expectedSet.Contains);
        return (double)relevant / topK.Length;
    }

    public static double ComputeContextRecall(
        IReadOnlyList<string> retrievedKeys,
        IReadOnlyList<string> expectedKeys,
        int k) =>
        ComputeRecallAtK(retrievedKeys, expectedKeys, k);

    public static double ComputeCitationPrecision(
        IReadOnlyList<string> citedKeys,
        IReadOnlyList<string> expectedCitationKeys)
    {
        if (citedKeys.Count == 0)
            return expectedCitationKeys.Count == 0 ? 1.0 : 0.0;

        var expectedSet = expectedCitationKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var validCitations = citedKeys.Count(expectedSet.Contains);
        return (double)validCitations / citedKeys.Count;
    }

    public static double ComputeAbstentionAccuracy(
        IReadOnlyList<(bool ExpectedAbstain, bool ActualAbstain)> cases)
    {
        if (cases.Count == 0)
            return 1.0;

        var correct = cases.Count(c => c.ExpectedAbstain == c.ActualAbstain);
        return (double)correct / cases.Count;
    }
}

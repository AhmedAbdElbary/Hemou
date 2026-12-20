using SharpYaml;
using SharpYaml.Events;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>
/// Pre-scans YAML parser events, before any node graph is composed, and measures the nodes that alias expansion
/// would add. Rejects billion-laughs style documents as soon as the expansion exceeds the configured budget;
/// subtree sizes saturate at the budget so the accounting can never overflow.
/// </summary>
public static class YamlAliasExpansionGuard
{
    public static long MeasureAliasExpansion(string text, long maxExpandedNodes, int maxDepth, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        var cap = maxExpandedNodes + 1;
        var anchorSizes = new Dictionary<string, long>(StringComparer.Ordinal);
        var openSizes = new List<long>();
        var openAnchors = new List<string?>();
        long aliasExpansion = 0;

        var parser = Parser.CreateParser(new StringReader(text));
        while (parser.MoveNext())
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (parser.Current)
            {
                case DocumentStart:
                    anchorSizes.Clear();
                    break;
                case AnchorAlias alias:
                    if (openAnchors.Contains(alias.Value, StringComparer.Ordinal))
                        throw new InvalidDataException("YAML document contains a recursive alias.");

                    if (!anchorSizes.TryGetValue(alias.Value, out var aliasSize))
                        throw new InvalidDataException($"YAML document references undefined alias '{alias.Value}'.");

                    aliasExpansion = Math.Min(cap, aliasExpansion + aliasSize);
                    if (aliasExpansion > maxExpandedNodes)
                    {
                        throw new ContractResolutionException(
                            ContractResolutionFailure.ExpandedNodesExceeded,
                            $"YAML alias expansion exceeds MaxExpandedNodes ({maxExpandedNodes}).");
                    }

                    AddToParent(openSizes, aliasSize, cap);
                    break;
                case Scalar scalar:
                    Complete(scalar.Anchor, 1, anchorSizes, openSizes, cap);
                    break;
                case MappingStart or SequenceStart:
                    if (openSizes.Count >= maxDepth)
                        throw new InvalidDataException($"YAML document exceeds the maximum nesting depth ({maxDepth}).");

                    openSizes.Add(1);
                    openAnchors.Add(((NodeEvent)parser.Current).Anchor);
                    break;
                case MappingEnd or SequenceEnd:
                    var size = openSizes[^1];
                    var anchor = openAnchors[^1];
                    openSizes.RemoveAt(openSizes.Count - 1);
                    openAnchors.RemoveAt(openAnchors.Count - 1);
                    Complete(anchor, size, anchorSizes, openSizes, cap);
                    break;
            }
        }

        return aliasExpansion;
    }

    private static void Complete(string? anchor, long size, Dictionary<string, long> anchorSizes, List<long> openSizes, long cap)
    {
        if (!string.IsNullOrEmpty(anchor))
            anchorSizes[anchor] = size;

        AddToParent(openSizes, size, cap);
    }

    private static void AddToParent(List<long> openSizes, long size, long cap)
    {
        if (openSizes.Count > 0)
            openSizes[^1] = Math.Min(cap, openSizes[^1] + size);
    }
}

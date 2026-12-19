using System.Text;
using System.Text.Json.Nodes;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Graph;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge.Graph;
using Hemou.Infrastructure.SoftwareKnowledge.Contracts;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

/// <summary>Shared, side-effect-free helpers for graph extractors (text decoding, evidence lines, document reading).</summary>
public static class GraphExtractionSupport
{
    private static readonly string[] VendoredSegments = ["vendor", "third_party", "external", "node_modules"];

    public static string GetText(GraphSourceFile file) =>
        Encoding.UTF8.GetString(file.Content.Span).TrimStart('\uFEFF');

    public static bool HasExtension(GraphSourceFile file, params string[] extensions)
    {
        var extension = Path.GetExtension(file.Path.Value);
        return extensions.Any(e => e.Equals(extension, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsVendored(GraphSourceFile file) =>
        file.Path.Value.Split('/').Any(s => VendoredSegments.Contains(s, StringComparer.OrdinalIgnoreCase));

    /// <summary>1-based line of the first occurrence of <paramref name="token"/> at or after <paramref name="startIndex"/>; 1 when absent.</summary>
    public static int FindLine(string text, string? token, int startIndex = 0)
    {
        if (string.IsNullOrEmpty(token) || startIndex < 0 || startIndex >= text.Length)
            return 1;

        var index = text.IndexOf(token, startIndex, StringComparison.Ordinal);
        return index < 0 ? 1 : LineAt(text, index);
    }

    /// <summary>1-based line containing character <paramref name="index"/>.</summary>
    public static int LineAt(string text, int index)
    {
        var line = 1;
        var end = Math.Min(index, text.Length);
        for (var i = 0; i < end; i++)
        {
            if (text[i] == '\n')
                line++;
        }

        return line;
    }

    public static EvidenceLocator Evidence(GraphSourceFile file, int line) =>
        new(file.Path, file.CommitSha, new LineRange(Math.Max(1, line), Math.Max(1, line)));

    /// <summary>
    /// Reads a YAML/JSON file into a JSON tree through the contract reader (alias-expansion and depth guards
    /// included). Only the file itself is in scope; no references are followed outside it.
    /// </summary>
    public static JsonNode ReadDocument(
        GraphSourceFile file,
        ApiContractParsingOptions options,
        CancellationToken cancellationToken)
    {
        var snapshot = new ContractSnapshotFile(file.Path.Value, file.FileHash, file.Content);
        var bundle = new ContractSnapshotBundle(null, file.CommitSha.Value, [snapshot]);
        using var resolver = new ImmutableSnapshotRefResolver(bundle, options, cancellationToken);
        return ContractDocumentReader.Read(snapshot, resolver);
    }

    /// <summary>Follows an internal <c>#/...</c> <c>$ref</c> chain inside <paramref name="root"/> (bounded).</summary>
    public static JsonNode? Deref(JsonNode? node, JsonNode root)
    {
        for (var hop = 0; hop < 16 && node is JsonObject obj && obj["$ref"] is JsonValue refValue; hop++)
        {
            if (!refValue.TryGetValue<string>(out var reference) || !reference.StartsWith("#/", StringComparison.Ordinal))
                return node;

            node = ResolvePointer(root, reference[2..]);
        }

        return node;
    }

    /// <summary>Last segment of a <c>$ref</c> pointer (e.g. <c>#/components/schemas/Order</c> =&gt; <c>Order</c>).</summary>
    public static string? RefLeaf(JsonNode? node)
    {
        if (node is not JsonObject obj || obj["$ref"] is not JsonValue value || !value.TryGetValue<string>(out var reference))
            return null;

        var leaf = reference[(reference.LastIndexOf('/') + 1)..].Trim();
        return leaf.Length == 0 ? null : Unescape(leaf);
    }

    public static string? GetString(JsonNode? node, string property) =>
        node is JsonObject obj && obj[property] is JsonValue value && value.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s)
            ? s.Trim()
            : null;

    private static JsonNode? ResolvePointer(JsonNode root, string pointer)
    {
        JsonNode? current = root;
        foreach (var raw in pointer.Split('/'))
        {
            var segment = Unescape(raw);
            current = current switch
            {
                JsonObject obj => obj[segment],
                JsonArray array when int.TryParse(segment, out var i) && i >= 0 && i < array.Count => array[i],
                _ => null
            };

            if (current is null)
                return null;
        }

        return current;
    }

    private static string Unescape(string segment) =>
        Uri.UnescapeDataString(segment).Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
}

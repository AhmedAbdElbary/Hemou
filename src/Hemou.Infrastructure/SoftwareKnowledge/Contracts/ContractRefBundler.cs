using System.Text.Json.Nodes;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>
/// Inlines external (cross-file) <c>$ref</c> targets of a YAML/JSON contract from the snapshot bundle so the
/// specification readers never need to load anything themselves. Internal refs of the main file are kept; refs
/// back into the main file are rewritten as internal refs; cycles are replaced by an
/// <c>x-hemou-circular-ref</c> marker instead of being expanded.
/// </summary>
public static class ContractRefBundler
{
    public const string CircularRefMarker = "x-hemou-circular-ref";

    public static JsonNode Bundle(string mainPath, JsonNode mainRoot, ImmutableSnapshotRefResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(mainPath);
        ArgumentNullException.ThrowIfNull(mainRoot);
        ArgumentNullException.ThrowIfNull(resolver);

        var documents = new Dictionary<string, JsonNode>(StringComparer.Ordinal) { [mainPath] = mainRoot };
        var root = mainRoot.DeepClone();
        return Rewrite(root, mainPath, mainPath, documents, new List<string>(), resolver);
    }

    /// <summary>Resolves a JSON pointer fragment (with or without the leading <c>#</c>) against a document.</summary>
    public static JsonNode? ResolvePointer(JsonNode root, string fragment)
    {
        ArgumentNullException.ThrowIfNull(root);
        var pointer = Uri.UnescapeDataString(fragment.TrimStart('#'));
        JsonNode? current = root;
        foreach (var rawSegment in pointer.Split('/').Skip(1))
        {
            var segment = rawSegment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            current = current switch
            {
                JsonObject obj => obj.TryGetPropertyValue(segment, out var child) ? child : null,
                JsonArray array when int.TryParse(segment, out var index) && index >= 0 && index < array.Count => array[index],
                _ => null
            };

            if (current is null)
                return null;
        }

        return current;
    }

    /// <summary>Follows internal <c>#/...</c> refs (bounded by MaxSchemaDepth) until a non-ref node is reached.</summary>
    public static JsonNode? Dereference(JsonNode? node, JsonNode root, ImmutableSnapshotRefResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(resolver);
        for (var depth = 0; node is JsonObject obj && TryGetRef(obj, out var reference) && reference.StartsWith('#'); depth++)
        {
            resolver.EnsureDepth(depth + 1);
            node = ResolvePointer(root, reference);
        }

        return node;
    }

    private static JsonNode Rewrite(
        JsonNode node,
        string currentFile,
        string mainPath,
        Dictionary<string, JsonNode> documents,
        List<string> stack,
        ImmutableSnapshotRefResolver resolver)
    {
        resolver.ThrowIfTimedOut();
        switch (node)
        {
            case JsonObject obj when TryGetRef(obj, out var reference):
                return ResolveReference(obj, reference, currentFile, mainPath, documents, stack, resolver);
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToArray())
                {
                    var child = obj[key];
                    if (child is null)
                        continue;

                    var rewritten = Rewrite(child, currentFile, mainPath, documents, stack, resolver);
                    if (!ReferenceEquals(rewritten, child))
                        obj[key] = rewritten;
                }

                return obj;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    var child = array[i];
                    if (child is null)
                        continue;

                    var rewritten = Rewrite(child, currentFile, mainPath, documents, stack, resolver);
                    if (!ReferenceEquals(rewritten, child))
                        array[i] = rewritten;
                }

                return array;
            default:
                return node;
        }
    }

    private static JsonNode ResolveReference(
        JsonObject refNode,
        string reference,
        string currentFile,
        string mainPath,
        Dictionary<string, JsonNode> documents,
        List<string> stack,
        ImmutableSnapshotRefResolver resolver)
    {
        var hashIndex = reference.IndexOf('#');
        var filePart = hashIndex >= 0 ? reference[..hashIndex] : reference;
        var fragment = hashIndex >= 0 ? reference[hashIndex..] : "#";

        string targetFile;
        if (filePart.Length == 0)
        {
            if (string.Equals(currentFile, mainPath, StringComparison.Ordinal))
                return refNode;

            targetFile = currentFile;
        }
        else
        {
            targetFile = resolver.ResolvePath(currentFile, filePart);
            if (string.Equals(targetFile, mainPath, StringComparison.Ordinal))
                return new JsonObject { ["$ref"] = fragment };
        }

        var key = $"{targetFile}{fragment}";
        if (stack.Contains(key, StringComparer.Ordinal))
            return new JsonObject { [CircularRefMarker] = key };

        resolver.EnsureDepth(stack.Count + 1);

        if (!documents.TryGetValue(targetFile, out var document))
        {
            document = ContractDocumentReader.Read(resolver.Load(targetFile), resolver);
            documents[targetFile] = document;
        }

        var target = ResolvePointer(document, fragment)
                     ?? throw new ContractResolutionException(
                         ContractResolutionFailure.NotFound,
                         $"Reference '{reference}' does not resolve to a node in '{targetFile}'.");

        var clone = target.DeepClone();
        resolver.CountExpandedNodes(ContractDocumentReader.CountNodes(clone));

        stack.Add(key);
        try
        {
            return Rewrite(clone, targetFile, mainPath, documents, stack, resolver);
        }
        finally
        {
            stack.RemoveAt(stack.Count - 1);
        }
    }

    private static bool TryGetRef(JsonObject obj, out string reference)
    {
        reference = string.Empty;
        if (!obj.TryGetPropertyValue("$ref", out var value) || value is not JsonValue jsonValue ||
            !jsonValue.TryGetValue<string>(out var text))
        {
            return false;
        }

        reference = text;
        return true;
    }
}

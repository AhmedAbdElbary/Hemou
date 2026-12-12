using System.Text.Json.Nodes;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>
/// Renders a (bundled) schema node to compact JSON with internal <c>#/...</c> refs expanded so each operation
/// chunk is self-contained. Cycles become <c>x-hemou-circular-ref</c> markers and expansion deeper than
/// <see cref="ApiContractParsingOptions.MaxSchemaDepth"/> becomes an <c>x-hemou-truncated-ref</c> marker.
/// </summary>
public static class ContractSchemaRenderer
{
    public const string TruncatedRefMarker = "x-hemou-truncated-ref";

    public static string? Render(JsonNode? schema, JsonNode documentRoot, ImmutableSnapshotRefResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(documentRoot);
        ArgumentNullException.ThrowIfNull(resolver);
        if (schema is null)
            return null;

        var expanded = Expand(schema, documentRoot, new List<string>(), resolver);
        return expanded.ToJsonString();
    }

    private static JsonNode Expand(JsonNode node, JsonNode root, List<string> stack, ImmutableSnapshotRefResolver resolver)
    {
        resolver.CountExpandedNodes(1);
        switch (node)
        {
            case JsonObject obj when obj.TryGetPropertyValue("$ref", out var refValue)
                                     && refValue is JsonValue value
                                     && value.TryGetValue<string>(out var reference)
                                     && reference.StartsWith('#'):
                if (stack.Contains(reference, StringComparer.Ordinal))
                    return new JsonObject { [ContractRefBundler.CircularRefMarker] = reference };

                if (stack.Count >= resolver.Options.MaxSchemaDepth)
                    return new JsonObject { [TruncatedRefMarker] = reference };

                var target = ContractRefBundler.ResolvePointer(root, reference);
                if (target is null)
                    return node.DeepClone();

                stack.Add(reference);
                try
                {
                    return Expand(target, root, stack, resolver);
                }
                finally
                {
                    stack.RemoveAt(stack.Count - 1);
                }

            case JsonObject obj:
                var copy = new JsonObject();
                foreach (var (key, child) in obj)
                    copy[key] = child is null ? null : Expand(child, root, stack, resolver);
                return copy;
            case JsonArray array:
                var items = new JsonArray();
                foreach (var child in array)
                    items.Add(child is null ? null : Expand(child, root, stack, resolver));
                return items;
            default:
                return node.DeepClone();
        }
    }
}

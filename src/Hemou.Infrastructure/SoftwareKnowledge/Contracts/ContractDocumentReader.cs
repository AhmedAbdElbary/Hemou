using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hemou.Application.SoftwareKnowledge;
using Microsoft.OpenApi.YamlReader;
using SharpYaml.Serialization;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>
/// Reads a YAML or JSON contract file from the bundle into a <see cref="JsonNode"/> tree. YAML alias expansion is
/// measured before conversion and charged to the resolver's expanded-node budget (billion-laughs protection).
/// </summary>
public static class ContractDocumentReader
{
    private const int MaxDocumentDepth = 256;

    public static JsonNode Read(ContractSnapshotFile file, ImmutableSnapshotRefResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(resolver);

        var text = Encoding.UTF8.GetString(file.Content.Span).TrimStart('\uFEFF');
        var isJson = Path.GetExtension(file.RelativePath).Equals(".json", StringComparison.OrdinalIgnoreCase)
                     || text.TrimStart().StartsWith('{');

        var node = isJson ? ReadJson(text) : ReadYaml(text, resolver);
        return node ?? throw new InvalidDataException($"Contract file '{file.RelativePath}' is empty.");
    }

    public static long CountNodes(JsonNode? node)
    {
        if (node is null)
            return 1;

        return node switch
        {
            JsonObject obj => 1 + obj.Sum(p => CountNodes(p.Value)),
            JsonArray array => 1 + array.Sum(CountNodes),
            _ => 1
        };
    }

    private static JsonNode? ReadJson(string text) =>
        JsonNode.Parse(
            text,
            documentOptions: new JsonDocumentOptions
            {
                MaxDepth = MaxDocumentDepth,
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });

    private static JsonNode? ReadYaml(string text, ImmutableSnapshotRefResolver resolver)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        if (stream.Documents.Count == 0)
            return null;

        var root = stream.Documents[0].RootNode;
        var distinct = new HashSet<YamlNode>(ReferenceEqualityComparer.Instance);
        var expanded = MeasureExpandedSize(root, new Dictionary<YamlNode, long>(ReferenceEqualityComparer.Instance), distinct, 0);
        resolver.CountExpandedNodes(Math.Max(0, expanded - distinct.Count));

        return YamlConverter.ToJsonNode(root);
    }

    private static long MeasureExpandedSize(
        YamlNode node,
        Dictionary<YamlNode, long> memo,
        HashSet<YamlNode> distinct,
        int depth)
    {
        if (depth > MaxDocumentDepth)
            throw new InvalidDataException($"YAML document exceeds the maximum nesting depth ({MaxDocumentDepth}).");

        if (memo.TryGetValue(node, out var known))
            return known;

        if (!distinct.Add(node))
            throw new InvalidDataException("YAML document contains a recursive alias.");

        long size = 1;
        switch (node)
        {
            case YamlMappingNode mapping:
                foreach (var (key, value) in mapping.Children)
                {
                    size += MeasureExpandedSize(key, memo, distinct, depth + 1);
                    size += MeasureExpandedSize(value, memo, distinct, depth + 1);
                }

                break;
            case YamlSequenceNode sequence:
                foreach (var child in sequence.Children)
                    size += MeasureExpandedSize(child, memo, distinct, depth + 1);
                break;
        }

        memo[node] = size;
        return size;
    }
}

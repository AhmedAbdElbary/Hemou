using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hemou.Application.SoftwareKnowledge;
using Microsoft.OpenApi.YamlReader;
using SharpYaml.Serialization;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>
/// Reads a YAML or JSON contract file from the bundle into a <see cref="JsonNode"/> tree. YAML alias expansion is
/// measured from parser events before the node graph is built and charged to the resolver's expanded-node budget (billion-laughs protection).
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
        // Alias expansion is measured from parser events and charged before any node graph is built or expanded.
        resolver.CountExpandedNodes(YamlAliasExpansionGuard.MeasureAliasExpansion(
            text,
            resolver.Options.MaxExpandedNodes,
            MaxDocumentDepth,
            resolver.Token));

        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        if (stream.Documents.Count == 0)
            return null;

        return YamlConverter.ToJsonNode(stream.Documents[0].RootNode);
    }}

using System.Text;
using System.Text.Json;
using System.Xml;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Hemou.ParseWorker;

public sealed class StructuredDataParser
{
    private const int MaxJsonDepth = 64;
    private const long MaxXmlCharacters = 10_000_000;

    public ParseOutcome Parse(Stream content, string fileName, WorkerLimits limits)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(limits);

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = Path.GetFileNameWithoutExtension(fileName)
        };

        return ext switch
        {
            ".json" => ParseJson(content, attributes),
            ".yaml" or ".yml" => ParseYaml(content, attributes),
            ".xml" => ParseXml(content, attributes),
            _ => ParseOutcome.Failed($"Unsupported structured data extension '{ext}'.")
        };
    }

    private static ParseOutcome ParseJson(Stream content, Dictionary<string, string> attributes)
    {
        try
        {
            using var doc = JsonDocument.Parse(content, new JsonDocumentOptions
            {
                MaxDepth = MaxJsonDepth,
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });

            var sb = new StringBuilder();
            FlattenJsonElement(doc.RootElement, string.Empty, sb);
            var text = TextSanitizer.Sanitize(sb.ToString());
            var blocks = string.IsNullOrWhiteSpace(text)
                ? Array.Empty<ParsedBlock>()
                : [new ParsedBlock(ParsedBlockKind.Paragraph, text, new BlockLocator())];

            return ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, [], [], 1));
        }
        catch (JsonException ex)
        {
            return ParseOutcome.Failed($"Malformed JSON document: {ex.Message}");
        }
    }

    private static void FlattenJsonElement(JsonElement element, string prefix, StringBuilder sb)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    var key = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                    FlattenJsonElement(prop.Value, key, sb);
                }
                break;

            case JsonValueKind.Array:
                var idx = 0;
                foreach (var item in element.EnumerateArray())
                {
                    FlattenJsonElement(item, $"{prefix}[{idx}]", sb);
                    idx++;
                }
                break;

            case JsonValueKind.String:
            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
                var val = element.ToString();
                if (!string.IsNullOrWhiteSpace(val))
                    sb.AppendLine(string.IsNullOrEmpty(prefix) ? val : $"{prefix}: {val}");
                break;
        }
    }

    private static ParseOutcome ParseYaml(Stream content, Dictionary<string, string> attributes)
    {
        try
        {
            using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            var yaml = new YamlStream();
            yaml.Load(reader);

            var sb = new StringBuilder();
            foreach (var document in yaml.Documents)
            {
                FlattenYamlNode(document.RootNode, string.Empty, sb, 0);
            }

            var text = TextSanitizer.Sanitize(sb.ToString());
            var blocks = string.IsNullOrWhiteSpace(text)
                ? Array.Empty<ParsedBlock>()
                : [new ParsedBlock(ParsedBlockKind.Paragraph, text, new BlockLocator())];

            return ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, [], [], 1));
        }
        catch (YamlException ex)
        {
            return ParseOutcome.Failed($"Malformed YAML document: {ex.Message}");
        }
    }

    private static void FlattenYamlNode(YamlNode node, string prefix, StringBuilder sb, int depth)
    {
        if (depth > MaxJsonDepth)
            return;

        switch (node)
        {
            case YamlMappingNode mapping:
                foreach (var entry in mapping.Children)
                {
                    var keyStr = entry.Key is YamlScalarNode ks ? ks.Value ?? string.Empty : entry.Key.ToString();
                    var nextPrefix = string.IsNullOrEmpty(prefix) ? keyStr : $"{prefix}.{keyStr}";
                    FlattenYamlNode(entry.Value, nextPrefix, sb, depth + 1);
                }
                break;

            case YamlSequenceNode seq:
                for (var i = 0; i < seq.Children.Count; i++)
                {
                    FlattenYamlNode(seq.Children[i], $"{prefix}[{i}]", sb, depth + 1);
                }
                break;

            case YamlScalarNode scalar:
                if (!string.IsNullOrWhiteSpace(scalar.Value))
                    sb.AppendLine(string.IsNullOrEmpty(prefix) ? scalar.Value : $"{prefix}: {scalar.Value}");
                break;
        }
    }

    private static ParseOutcome ParseXml(Stream content, Dictionary<string, string> attributes)
    {
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxXmlCharacters,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true
            };

            using var reader = XmlReader.Create(content, settings);
            var sb = new StringBuilder();
            var pathStack = new Stack<string>();

            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        pathStack.Push(reader.LocalName);
                        if (reader.HasAttributes)
                        {
                            var currentPath = string.Join(".", pathStack.Reverse());
                            while (reader.MoveToNextAttribute())
                            {
                                var attrVal = TextSanitizer.Sanitize(reader.Value);
                                if (!string.IsNullOrWhiteSpace(attrVal))
                                    sb.AppendLine($"{currentPath}.@{reader.LocalName}: {attrVal}");
                            }
                            reader.MoveToElement();
                        }
                        if (reader.IsEmptyElement)
                            pathStack.Pop();
                        break;

                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                        var textVal = TextSanitizer.Sanitize(reader.Value);
                        if (!string.IsNullOrWhiteSpace(textVal))
                        {
                            var currentPath = string.Join(".", pathStack.Reverse());
                            sb.AppendLine(string.IsNullOrEmpty(currentPath) ? textVal : $"{currentPath}: {textVal}");
                        }
                        break;

                    case XmlNodeType.EndElement:
                        if (pathStack.Count > 0)
                            pathStack.Pop();
                        break;
                }
            }

            var text = TextSanitizer.Sanitize(sb.ToString());
            var blocks = string.IsNullOrWhiteSpace(text)
                ? Array.Empty<ParsedBlock>()
                : [new ParsedBlock(ParsedBlockKind.Paragraph, text, new BlockLocator())];

            return ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, [], [], 1));
        }
        catch (XmlException ex)
        {
            return ParseOutcome.Failed($"Malformed or prohibited XML document: {ex.Message}");
        }
    }
}

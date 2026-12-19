using System.Text;
using System.Text.Json;
using Hemou.Domain.SoftwareKnowledge;

namespace Hemou.Application.SoftwareKnowledge;

/// <summary>
/// Detects API contract files: <c>.proto</c> files, and <c>.yaml</c>/<c>.yml</c>/<c>.json</c> files whose root
/// object declares an <c>openapi</c> or <c>asyncapi</c> key.
/// </summary>
public static class ApiContractFileDetector
{
    public static bool IsCandidatePath(string relativePath)
    {
        var extension = Path.GetExtension(relativePath);
        return extension.Equals(".proto", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".yml", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".json", StringComparison.OrdinalIgnoreCase);
    }

    public static ContractKind? Detect(string relativePath, ReadOnlySpan<byte> content)
    {
        if (!IsCandidatePath(relativePath))
            return null;

        if (Path.GetExtension(relativePath).Equals(".proto", StringComparison.OrdinalIgnoreCase))
            return ContractKind.Protobuf;

        var text = Encoding.UTF8.GetString(content).TrimStart('\uFEFF');
        return text.TrimStart().StartsWith('{') ? DetectJsonRoot(text) : DetectYamlRoot(text);
    }

    private static ContractKind? DetectJsonRoot(string text)
    {
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), new JsonReaderOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1)
                {
                    var kind = MapRootKey(reader.GetString());
                    if (kind is not null)
                        return kind;
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private static ContractKind? DetectYamlRoot(string text)
    {
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0 || char.IsWhiteSpace(line[0]) || line[0] is '#' or '-' or '%')
                continue;

            var colon = line.IndexOf(':');
            if (colon <= 0)
                continue;

            var kind = MapRootKey(line[..colon].Trim().Trim('"', '\''));
            if (kind is not null)
                return kind;
        }

        return null;
    }

    private static ContractKind? MapRootKey(string? key) => key switch
    {
        "openapi" => ContractKind.OpenApi,
        "asyncapi" => ContractKind.AsyncApi,
        _ => null
    };
}
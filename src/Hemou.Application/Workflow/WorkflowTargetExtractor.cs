using System.Text.Json;

namespace Hemou.Application.Workflow;

internal static class WorkflowTargetExtractor
{
    public static string ExtractTargetResource(string argumentsJson)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var root = doc.RootElement;

        if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(idEl.GetString()))
            return idEl.GetString()!.Trim();

        if (root.TryGetProperty("assetTag", out var tagEl) && tagEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(tagEl.GetString()))
            return tagEl.GetString()!.Trim();

        return "new";
    }
}

using System.Text.Json;
using Hemou.Application.Workflow;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class GetAssetDetailsTool(MockInternalApiClient client) : IReadToolExecutor
{
    public string ToolName => "get_asset_details";

    public async Task<Result<string>> ExecuteAsync(
        string argumentsJson,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var tag = doc.RootElement.GetProperty("tag").GetString()!;
        var encodedTag = Uri.EscapeDataString(tag.Trim());
        return await client.GetAsync($"/assets/{encodedTag}", resolvedBearerToken, cancellationToken);
    }
}

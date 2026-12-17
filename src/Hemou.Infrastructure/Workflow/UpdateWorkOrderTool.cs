using System.Text.Json;
using Hemou.Domain.Workflow;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class UpdateWorkOrderTool(MockInternalApiClient client)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string ToolName => "update_work_order";

    public async Task<Result<ActionDiff>> BuildDiffAsync(
        string argumentsJson,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var root = doc.RootElement;
        var id = root.GetProperty("id").GetString()!.Trim();

        var currentResult = await client.GetWithETagAsync(
            $"/work-orders/{Uri.EscapeDataString(id)}",
            resolvedBearerToken,
            cancellationToken);

        if (currentResult.IsFailure)
            return Result.Failure<ActionDiff>(currentResult.Error);

        using var currentDoc = JsonDocument.Parse(currentResult.Value.Body);
        var current = currentDoc.RootElement;

        var title = GetOptionalString(root, "title") ?? current.GetProperty("title").GetString()!;
        var priority = GetOptionalString(root, "priority") ?? current.GetProperty("priority").GetString()!;
        var status = GetOptionalString(root, "status") ?? current.GetProperty("status").GetString()!;
        var assignedTeam = GetOptionalString(root, "assignedTeam") ?? current.GetProperty("assignedTeam").GetString()!;
        var dueDate = GetOptionalString(root, "dueDate") ?? current.GetProperty("dueDate").GetString()!;

        var afterState = JsonSerializer.Serialize(new
        {
            id = current.GetProperty("id").GetString()!,
            assetTag = current.GetProperty("assetTag").GetString()!,
            title,
            priority,
            status,
            assignedTeam,
            dueDate
        }, JsonOptions);

        var diff = new ActionDiff(
            currentResult.Value.Body,
            afterState,
            argumentsJson,
            currentResult.Value.ETag);

        return Result.Success(diff);
    }

    public async Task<Result<MockInternalApiResponse>> DispatchAsync(
        string argumentsJson,
        string idempotencyKey,
        string expectedETag,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var id = doc.RootElement.GetProperty("id").GetString()!.Trim();

        return await client.PatchWithPreconditionAsync(
            $"/work-orders/{Uri.EscapeDataString(id)}",
            argumentsJson,
            idempotencyKey,
            expectedETag,
            resolvedBearerToken,
            cancellationToken);
    }

    private static string? GetOptionalString(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var el) || el.ValueKind != JsonValueKind.String)
            return null;

        var value = el.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

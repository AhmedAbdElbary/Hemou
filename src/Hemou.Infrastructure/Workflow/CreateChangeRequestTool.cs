using System.Text.Json;
using Hemou.Domain.Workflow;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class CreateChangeRequestTool(MockInternalApiClient client)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string ToolName => "create_change_request";

    public Task<Result<ActionDiff>> BuildDiffAsync(
        string argumentsJson,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var root = doc.RootElement;
        var assetTag = root.GetProperty("assetTag").GetString()!.Trim();
        var title = root.GetProperty("title").GetString()!.Trim();
        var summary = root.GetProperty("summary").GetString()!.Trim();
        var requestedBy = root.TryGetProperty("requestedBy", out var rb) && rb.ValueKind == JsonValueKind.String
            ? rb.GetString()?.Trim()
            : null;
        if (string.IsNullOrWhiteSpace(requestedBy))
            requestedBy = ExtractSubjectFromJwt(resolvedBearerToken);

        var afterPayload = JsonSerializer.Serialize(new
        {
            assetTag,
            title,
            summary,
            status = "PendingApproval",
            requestedBy
        }, JsonOptions);

        var finalArgs = JsonSerializer.Serialize(new
        {
            assetTag,
            title,
            summary,
            requestedBy
        }, JsonOptions);

        var diff = new ActionDiff("{}", afterPayload, finalArgs, targetVersionETag: null);
        return Task.FromResult(Result.Success(diff));
    }

    public async Task<Result<MockInternalApiResponse>> DispatchAsync(
        string argumentsJson,
        string idempotencyKey,
        string? expectedETag,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        _ = expectedETag;
        return await client.PostWithIdempotencyAsync(
            "/change-requests",
            argumentsJson,
            idempotencyKey,
            resolvedBearerToken,
            cancellationToken);
    }

    private static string? ExtractSubjectFromJwt(string bearerToken)
    {
        var parts = bearerToken.Split('.');
        if (parts.Length < 2)
            return null;

        try
        {
            var padded = parts[1].Replace('-', '+').Replace('_', '/');
            switch (padded.Length % 4)
            {
                case 2: padded += "=="; break;
                case 3: padded += "="; break;
            }

            using var doc = JsonDocument.Parse(Convert.FromBase64String(padded));
            return doc.RootElement.TryGetProperty("sub", out var subEl) && subEl.ValueKind == JsonValueKind.String
                ? subEl.GetString()?.Trim()
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

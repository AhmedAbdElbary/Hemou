using Hemou.Application.Audit;
using Hemou.Domain.Audit;
using Hemou.Infrastructure.Identity;
using Mediator;

namespace Hemou.Api.Endpoints;

public static class AuditEndpoints
{
    public static void MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/audit")
            .RequireAuthorization(HemouAuthorizationPolicies.RequireAdmin);

        group.MapGet(string.Empty, async (
            string? actor,
            DateTimeOffset? from,
            DateTimeOffset? to,
            string? tool,
            string? actionType,
            int? limit,
            int? offset,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var filter = new AuditFilter(
                actor,
                from,
                to,
                tool,
                actionType,
                limit ?? 100,
                offset ?? 0);

            var entries = await mediator.Send(new ListAuditEntriesQuery(filter), ct);
            return Results.Ok(entries);
        });

        group.MapGet("/export", async (
            string? format,
            string? actor,
            DateTimeOffset? from,
            DateTimeOffset? to,
            string? tool,
            string? actionType,
            int? limit,
            int? offset,
            IMediator mediator,
            CancellationToken ct) =>
        {
            AuditExportFormat exportFormat;
            if (string.IsNullOrWhiteSpace(format) || string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
            {
                exportFormat = AuditExportFormat.Json;
            }
            else if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
            {
                exportFormat = AuditExportFormat.Csv;
            }
            else
            {
                return Results.BadRequest(new { error = "Unsupported export format. Allowed values: csv, json." });
            }

            var filter = new AuditFilter(
                actor,
                from,
                to,
                tool,
                actionType,
                limit ?? 1000,
                offset ?? 0);

            var result = await mediator.Send(new ExportAuditEntriesQuery(filter, exportFormat), ct);
            return Results.File(
                System.Text.Encoding.UTF8.GetBytes(result.Content),
                result.ContentType,
                result.FileName);
        });

        group.MapGet("/verify", async (
            IMediator mediator,
            CancellationToken ct) =>
        {
            var result = await mediator.Send(new VerifyAuditChainQuery(), ct);
            return Results.Ok(new
            {
                status = result.Status.ToString(),
                message = result.Message,
                checkedEntries = result.CheckedEntries,
                missingPayloads = result.MissingPayloads,
                brokenAtSequence = result.BrokenAtSequence
            });
        });
    }
}

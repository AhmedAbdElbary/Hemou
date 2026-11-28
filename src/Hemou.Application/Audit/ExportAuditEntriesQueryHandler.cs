using System.Globalization;
using System.Text;
using System.Text.Json;
using Hemou.Application.Audit.Contracts;
using Mediator;

namespace Hemou.Application.Audit;

public sealed class ExportAuditEntriesQueryHandler(
    IAuditReadStore readStore,
    IPiiRedactor piiRedactor)
    : IQueryHandler<ExportAuditEntriesQuery, AuditExportResult>
{
    public async ValueTask<AuditExportResult> Handle(
        ExportAuditEntriesQuery query,
        CancellationToken cancellationToken)
    {
        var entries = await readStore.ListAsync(query.Filter, cancellationToken);
        var redactedEntries = entries
            .Select(e => e with
            {
                ActorPrincipal = piiRedactor.RedactText(e.ActorPrincipal),
                PayloadJson = e.PayloadJson is null ? null : piiRedactor.RedactJson(e.PayloadJson)
            })
            .ToArray();

        if (query.Format == AuditExportFormat.Csv)
        {
            var csv = BuildCsv(redactedEntries);
            return new AuditExportResult("text/csv", "audit-export.csv", csv);
        }

        var json = JsonSerializer.Serialize(redactedEntries, new JsonSerializerOptions
        {
            WriteIndented = true
        });
        return new AuditExportResult("application/json", "audit-export.json", json);
    }

    private static string BuildCsv(IReadOnlyList<AuditEntryDto> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("sequence_number,id,occurred_at_utc,actor_principal,action_type,correlation_id,resource_id,payload_digest,prev_hash,entry_hash,chain_version,payload_json");

        foreach (var e in entries)
        {
            sb.Append(e.SequenceNumber.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(EscapeCsv(e.Id.ToString("D"))).Append(',');
            sb.Append(EscapeCsv(e.OccurredAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))).Append(',');
            sb.Append(EscapeCsv(e.ActorPrincipal)).Append(',');
            sb.Append(EscapeCsv(e.ActionType)).Append(',');
            sb.Append(EscapeCsv(e.CorrelationId)).Append(',');
            sb.Append(EscapeCsv(e.ResourceId)).Append(',');
            sb.Append(EscapeCsv(e.PayloadDigest)).Append(',');
            sb.Append(EscapeCsv(e.PrevHash)).Append(',');
            sb.Append(EscapeCsv(e.EntryHash)).Append(',');
            sb.Append(e.ChainVersion.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.AppendLine(EscapeCsv(e.PayloadJson ?? string.Empty));
        }

        return sb.ToString();
    }

    private static string EscapeCsv(string value)
    {
        var neutralized = value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
            ? $"'{value}"
            : value;

        if (neutralized.Contains(',') || neutralized.Contains('"') || neutralized.Contains('\n') || neutralized.Contains('\r'))
            return $"\"{neutralized.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

        return neutralized;
    }
}

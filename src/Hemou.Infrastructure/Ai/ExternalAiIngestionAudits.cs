using System.Diagnostics;
using Hemou.Application.Admin;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Knowledge.Contracts;

namespace Hemou.Infrastructure.Ai;

internal static class ExternalAiIngestionAudits
{
    public static ExternalAiIngestionAuditedV1 Create(
        AdminAiProviderDto provider,
        IngestionAiStage stage,
        string sourceName,
        Guid? documentId,
        string outcome,
        string? reason,
        long? inputTokens = null,
        long? outputTokens = null,
        long latencyMs = 0) =>
        new(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
            provider.Id,
            provider.Provider,
            provider.Model,
            stage.ToString(),
            sourceName,
            documentId,
            inputTokens,
            outputTokens,
            latencyMs,
            outcome,
            reason);
}

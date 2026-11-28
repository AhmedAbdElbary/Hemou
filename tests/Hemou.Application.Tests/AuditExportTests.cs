using Hemou.Application.Audit;
using Hemou.Domain.Audit;

namespace Hemou.Application.Tests;

public sealed class AuditExportTests
{
    [Theory]
    [InlineData("=cmd|'/C calc'!A0")]
    [InlineData("+1+1")]
    [InlineData("-1+1")]
    [InlineData("@SUM(1,1)")]
    [InlineData("\tformula")]
    [InlineData("\rformula")]
    public async Task ExportCsv_NeutralizesFormulaInjectionCells(string maliciousActor)
    {
        var readStore = new StubAuditReadStore([
            new AuditEntryDto(
                1,
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                maliciousActor,
                "ReadToolInvoked",
                "corr-1",
                "tool:test",
                new string('a', 64),
                new string('0', 64),
                new string('b', 64),
                1,
                "{\"note\":\"ok\"}")
        ]);

        var handler = new ExportAuditEntriesQueryHandler(readStore, new PassthroughRedactor());
        var result = await handler.Handle(new ExportAuditEntriesQuery(new AuditFilter(), AuditExportFormat.Csv), CancellationToken.None);

        Assert.Equal("text/csv", result.ContentType);
        Assert.Contains($"'{maliciousActor}", result.Content, StringComparison.Ordinal);
        Assert.DoesNotContain($",{maliciousActor},", result.Content, StringComparison.Ordinal);
    }

    private sealed class StubAuditReadStore(IReadOnlyList<AuditEntryDto> entries) : IAuditReadStore
    {
        public Task<IReadOnlyList<AuditEntryDto>> ListAsync(AuditFilter filter, CancellationToken cancellationToken = default) =>
            Task.FromResult(entries);

        public Task<IReadOnlyList<AuditVerificationEntry>> GetAllForVerificationAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditVerificationEntry>>([]);
    }

    private sealed class PassthroughRedactor : IPiiRedactor
    {
        public string RedactText(string input) => input;
        public string RedactJson(string json) => json;
    }
}

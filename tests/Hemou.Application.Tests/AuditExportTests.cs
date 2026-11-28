using Hemou.Application.Audit;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Evaluation;
using Hemou.Domain.Audit;
using Hemou.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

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

    [Fact]
    public async Task UnitOfWorkBehavior_DrainsOutboxOnRollback_SoOriginalHandlerExceptionIsNotMasked()
    {
        var outbox = new TrackingOutbox();
        var uow = new RollbackDrainingUnitOfWork(outbox);
        var services = new ServiceCollection();
        services.AddSingleton<Hemou.Application.Common.IUnitOfWork>(uow);
        using var sp = services.BuildServiceProvider();

        var behavior = new Hemou.Application.Common.Behaviors.UnitOfWorkBehavior<RunEvaluationCommand, Result<EvalRunSummaryDto>>(sp);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await behavior.Handle(
                new RunEvaluationCommand(),
                (_, _) =>
                {
                    outbox.Enqueue(new Hemou.Application.Audit.Contracts.ReadToolInvokedV1(
                        Guid.NewGuid(), DateTimeOffset.UtcNow, "c", "u", "t", "s", 1));
                    throw new InvalidOperationException("Original handler failure");
                },
                CancellationToken.None));

        Assert.Equal("Original handler failure", ex.Message);
        Assert.Empty(outbox.Drain()); // drained on rollback, will not throw on scope dispose
    }

    private sealed class TrackingOutbox : Hemou.Application.Common.IIntegrationEventOutbox
    {
        private readonly List<Hemou.Application.Common.IIntegrationEvent> _items = [];
        public void Enqueue(Hemou.Application.Common.IIntegrationEvent integrationEvent) => _items.Add(integrationEvent);
        public IReadOnlyList<Hemou.Application.Common.IIntegrationEvent> Drain()
        {
            var copy = _items.ToArray();
            _items.Clear();
            return copy;
        }
        public Task PersistImmediateAsync(Hemou.Application.Common.IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class RollbackDrainingUnitOfWork(TrackingOutbox outbox) : Hemou.Application.Common.IUnitOfWork
    {
        public Task BeginAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            outbox.Drain();
            return Task.CompletedTask;
        }
        public IReadOnlyCollection<Hemou.SharedKernel.IDomainEvent> CollectAndClearDomainEvents() => [];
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

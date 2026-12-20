using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Conversation.Contracts;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Identity.Privacy;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Identity;

namespace Hemou.Application.Tests;

public sealed class DataSubjectRequestTests
{
    [Fact]
    public void DataSubjectRequest_Deletion_CompletesIdempotentlyWhenAllFourStepsRecorded()
    {
        var now = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        var dsr = DataSubjectRequest.CreateDeletion(
            DataSubjectRequestId.New(),
            "user-1",
            "user-1",
            "gdpr",
            now);

        Assert.Equal(DataSubjectRequestStatus.InProgress, dsr.Status);
        Assert.Null(dsr.CompletedAtUtc);
        Assert.Single(dsr.DomainEvents);
        Assert.IsType<DataSubjectDeletionRequested>(dsr.DomainEvents.First());

        Assert.False(dsr.RecordStepCompleted(DataSubjectRequest.StepConversation, now.AddSeconds(1)));
        Assert.False(dsr.RecordStepCompleted(DataSubjectRequest.StepConversation, now.AddSeconds(2)));
        Assert.False(dsr.RecordStepCompleted(DataSubjectRequest.StepWorkflow, now.AddSeconds(3)));
        Assert.False(dsr.RecordStepCompleted(DataSubjectRequest.StepKnowledgeRetrieval, now.AddSeconds(4)));

        Assert.True(dsr.RecordStepCompleted(DataSubjectRequest.StepAudit, now.AddSeconds(5)));
        Assert.Equal(DataSubjectRequestStatus.Completed, dsr.Status);
        Assert.Equal(now.AddSeconds(5), dsr.CompletedAtUtc);
        Assert.Equal(4, dsr.CompletedSteps.Count);
        Assert.Equal(2, dsr.DomainEvents.Count);
        Assert.IsType<DataSubjectDeletionCompleted>(dsr.DomainEvents.Last());

        // Redelivery after completion is a no-op
        Assert.False(dsr.RecordStepCompleted(DataSubjectRequest.StepAudit, now.AddSeconds(10)));
        Assert.Equal(2, dsr.DomainEvents.Count);
    }

    [Fact]
    public async Task ExportUserDataHandler_NonAdminTargetingOther_ReturnsForbidden()
    {
        var repo = new InMemoryDsrRepository();
        var userAccessor = new StubCurrentUserAccessor(new AuthenticatedUser("user-a", "A", null, [HemouRole.Reader], []));
        var outbox = new RecordingOutbox();

        var handler = new ExportUserDataHandler(repo, userAccessor, outbox);
        var result = await handler.Handle(new ExportUserDataCommand("user-b", null), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("privacy.forbidden", result.Error.Code);
        Assert.Empty(repo.Items);
        Assert.Empty(outbox.Enqueued);
    }

    [Fact]
    public async Task ExportUserDataHandler_AdminTargetingOther_SucceedsAndAudits()
    {
        var repo = new InMemoryDsrRepository();
        var userAccessor = new StubCurrentUserAccessor(new AuthenticatedUser("admin-1", "Admin", null, [HemouRole.Admin], []));
        var outbox = new RecordingOutbox();

        var handler = new ExportUserDataHandler(repo, userAccessor, outbox);
        var result = await handler.Handle(new ExportUserDataCommand("user-b", "support"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("user-b", result.Value.SubjectId);
        Assert.Equal("admin-1", result.Value.RequestedBy);
        Assert.Equal("Completed", result.Value.Status);
        var auditEvt = Assert.IsType<DataSubjectRequestActionedV1>(Assert.Single(outbox.Enqueued));
        Assert.Equal("admin-1", auditEvt.ActorPrincipal);
        Assert.Equal("user-b", auditEvt.SubjectId);
    }

    [Fact]
    public async Task DeleteUserDataHandler_Self_EnqueuesDeletionRequested_WithDerivedAliases_AndFiltersShortOnes()
    {
        var repo = new InMemoryDsrRepository();
        var userAccessor = new StubCurrentUserAccessor(
            new AuthenticatedUser("user-a", "Alice Mercer", "alice@hemou.local", [HemouRole.Reader], []),
            ["Alice Mercer", "al", "alice@hemou.local", "user-a"]);
        var outbox = new RecordingOutbox();

        var handler = new DeleteUserDataHandler(repo, userAccessor, outbox);
        var result = await handler.Handle(new DeleteUserDataCommand(null, "forget me"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("InProgress", result.Value.Status);
        var evt = Assert.IsType<UserDataDeletionRequestedV1>(Assert.Single(outbox.Enqueued));
        Assert.Equal("user-a", evt.SubjectId);
        Assert.NotNull(evt.SubjectAliases);
        Assert.Contains("Alice Mercer", evt.SubjectAliases);
        Assert.Contains("alice@hemou.local", evt.SubjectAliases);
        Assert.DoesNotContain("al", evt.SubjectAliases);
        Assert.DoesNotContain("user-a", evt.SubjectAliases);
    }

    [Fact]
    public async Task DownloadDataSubjectExportHandler_ExpiredExport_ReturnsExpiredError()
    {
        var createdAt = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var dsrId = Guid.NewGuid();
        var readStore = new StubDsrReadStore(new DataSubjectRequestDto(
            dsrId,
            "Export",
            "user-a",
            "Completed",
            "user-a",
            createdAt,
            createdAt,
            null,
            []));

        var userAccessor = new StubCurrentUserAccessor(new AuthenticatedUser("user-a", "A", null, [HemouRole.Reader], []));
        var privacySettings = new StubPrivacySettingsProvider(new PrivacySettingsDto(24, 365, "gdpr-erasure"));
        var clock = new FixedTimeProvider(createdAt.AddHours(25));

        var handler = new DownloadDataSubjectExportHandler(
            readStore,
            userAccessor,
            privacySettings,
            new EmptyConversationDsrReadStore(),
            new EmptyWorkflowDsrReadStore(),
            new EmptyKnowledgeDsrReadStore(),
            new EmptyAuditDsrReadStore(),
            clock);

        var result = await handler.Handle(new DownloadDataSubjectExportQuery(dsrId), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("privacy.export_expired", result.Error.Code);
    }

    private sealed class InMemoryDsrRepository : IDataSubjectRequestRepository
    {
        public List<DataSubjectRequest> Items { get; } = [];

        public Task<DataSubjectRequest?> GetByIdAsync(DataSubjectRequestId id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(x => x.Id == id));

        public Task AddAsync(DataSubjectRequest request, CancellationToken cancellationToken = default)
        {
            Items.Add(request);
            return Task.CompletedTask;
        }
    }

    private sealed class StubDsrReadStore(DataSubjectRequestDto? item) : IDataSubjectRequestReadStore
    {
        public Task<DataSubjectRequestDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(item is not null && item.Id == id ? item : null);

        public Task<IReadOnlyList<DataSubjectRequestDto>> ListAsync(string? subjectId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DataSubjectRequestDto>>(item is null ? [] : [item]);
    }

    private sealed class StubCurrentUserAccessor(
        AuthenticatedUser? user,
        IReadOnlyList<string>? aliases = null) : ICurrentUserAccessor
    {
        public string? GetCurrentUserSubject() => user?.Subject;
        public AuthenticatedUser? GetCurrentUser() => user;
        public AuthenticatedUser GetRequiredUser() => user ?? throw new InvalidOperationException();
        public IReadOnlyList<string> GetCurrentUserAliases() => aliases ?? [];
    }

    private sealed class StubPrivacySettingsProvider(PrivacySettingsDto settings) : IPrivacySettingsProvider
    {
        public PrivacySettingsDto GetSettings() => settings;
    }

    private sealed class RecordingOutbox : IIntegrationEventOutbox
    {
        public List<IIntegrationEvent> Enqueued { get; } = [];
        public void Enqueue(IIntegrationEvent integrationEvent) => Enqueued.Add(integrationEvent);
        public IReadOnlyList<IIntegrationEvent> Drain() => Enqueued;
        public Task PersistImmediateAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
        {
            Enqueued.Add(integrationEvent);
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class EmptyConversationDsrReadStore : IConversationDsrReadStore
    {
        public Task<IReadOnlyList<DsrConversationExportDto>> ExportSubjectDataAsync(string subjectId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DsrConversationExportDto>>([]);
    }

    private sealed class EmptyWorkflowDsrReadStore : IWorkflowDsrReadStore
    {
        public Task<DsrWorkflowExportDto> ExportSubjectDataAsync(string subjectId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DsrWorkflowExportDto([], []));
    }

    private sealed class EmptyKnowledgeDsrReadStore : IKnowledgeDsrReadStore
    {
        public Task<IReadOnlyList<DsrDocumentExportDto>> ExportSubjectDataAsync(string subjectId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DsrDocumentExportDto>>([]);
    }

    private sealed class EmptyAuditDsrReadStore : IAuditDsrReadStore
    {
        public Task<IReadOnlyList<DsrAuditEntryExportDto>> ExportSubjectDataAsync(string subjectId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DsrAuditEntryExportDto>>([]);
    }
}

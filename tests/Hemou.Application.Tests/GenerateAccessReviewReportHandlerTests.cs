using System.Text.Json;
using Hemou.Application.Admin;
using Hemou.Application.Admin.Queries;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Identity.Contracts;
using Hemou.Domain.Identity;
using Hemou.SharedKernel;

namespace Hemou.Application.Tests;

public sealed class GenerateAccessReviewReportHandlerTests
{
    [Fact]
    public async Task Handle_NonAdminUser_ReturnsForbidden_WithoutAuditing()
    {
        var readStore = new StubAccessReviewReadStore([], []);
        var userAccessor = new StubCurrentUserAccessor(new AuthenticatedUser("eng-1", "Eng", null, [HemouRole.Engineer], ["engineering"]));
        var settings = new StubComplianceSettingsProvider(new ComplianceSettings(true, "1.0"));
        var outbox = new RecordingOutbox();
        var dispatcher = new RecordingDomainEventDispatcher();

        var handler = new GenerateAccessReviewReportHandler(readStore, userAccessor, settings, outbox, dispatcher);
        var result = await handler.Handle(new GenerateAccessReviewReportQuery(AccessReviewExportFormat.Json), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("compliance.forbidden", result.Error.Code);
        Assert.Empty(outbox.Persisted);
        Assert.Empty(dispatcher.Events);
    }

    [Fact]
    public async Task Handle_WhenDisabled_ReturnsDisabledError()
    {
        var readStore = new StubAccessReviewReadStore([], []);
        var userAccessor = new StubCurrentUserAccessor(new AuthenticatedUser("admin-1", "Admin", null, [HemouRole.Admin], []));
        var settings = new StubComplianceSettingsProvider(new ComplianceSettings(false, "1.0"));

        var handler = new GenerateAccessReviewReportHandler(readStore, userAccessor, settings);
        var result = await handler.Handle(new GenerateAccessReviewReportQuery(AccessReviewExportFormat.Json), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("compliance.access_review_disabled", result.Error.Code);
    }

    [Fact]
    public async Task Handle_AdminUser_JsonAndCsv_EmitsAuditAndDomainEvent_AndNeutralizesCsv()
    {
        var grants = new[]
        {
            new PrincipalAclGrantDto("group:engineering", "SourceDefault", "eng-docs", 1, "Document (enabled)", DateTimeOffset.UtcNow)
        };
        var principals = new[]
        {
            new ObservedPrincipalDto("=cmd|'/C calc'!A0", ["audit.audit_entries"], "None persisted", 3, DateTimeOffset.UtcNow)
        };

        var readStore = new StubAccessReviewReadStore(grants, principals);
        var userAccessor = new StubCurrentUserAccessor(new AuthenticatedUser("admin-1", "Admin", null, [HemouRole.Admin], []));
        var settings = new StubComplianceSettingsProvider(new ComplianceSettings(true, "2.1"));
        var outbox = new RecordingOutbox();
        var dispatcher = new RecordingDomainEventDispatcher();

        var handler = new GenerateAccessReviewReportHandler(readStore, userAccessor, settings, outbox, dispatcher);

        var jsonResult = await handler.Handle(new GenerateAccessReviewReportQuery(AccessReviewExportFormat.Json), CancellationToken.None);
        Assert.True(jsonResult.IsSuccess);
        Assert.Equal("application/json", jsonResult.Value.ContentType);

        var parsed = JsonSerializer.Deserialize<AccessReviewReportDto>(
            jsonResult.Value.Content,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(parsed);
        Assert.Equal("admin-1", parsed.GeneratedBy);
        Assert.Equal("2.1", parsed.RetentionPolicyVersion);
        Assert.Equal(5, parsed.RolePermissionMatrix.Items.Count);
        Assert.Single(parsed.PrincipalAclGrants.Items);
        Assert.Single(parsed.ObservedPrincipals.Items);

        var csvResult = await handler.Handle(new GenerateAccessReviewReportQuery(AccessReviewExportFormat.Csv), CancellationToken.None);
        Assert.True(csvResult.IsSuccess);
        Assert.Equal("text/csv", csvResult.Value.ContentType);
        Assert.Contains("'=cmd|'/C calc'!A0", csvResult.Value.Content, StringComparison.Ordinal);

        Assert.Equal(2, outbox.Persisted.Count);
        var auditEvt = Assert.IsType<AccessReviewExportedV1>(outbox.Persisted[0]);
        Assert.Equal("AccessReviewExported", auditEvt.EventType);
        Assert.Equal("admin-1", auditEvt.ActorPrincipal);
        Assert.Equal("2.1", auditEvt.RetentionPolicyVersion);

        Assert.Equal(2, dispatcher.Events.Count);
        Assert.IsType<AccessReviewExported>(dispatcher.Events[0]);
    }

    private sealed class StubAccessReviewReadStore(
        IReadOnlyList<PrincipalAclGrantDto> grants,
        IReadOnlyList<ObservedPrincipalDto> principals) : IAccessReviewReadStore
    {
        public Task<IReadOnlyList<PrincipalAclGrantDto>> ListPrincipalAclGrantsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(grants);

        public Task<IReadOnlyList<ObservedPrincipalDto>> ListObservedPrincipalsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(principals);
    }

    private sealed class StubCurrentUserAccessor(AuthenticatedUser? user) : ICurrentUserAccessor
    {
        public string? GetCurrentUserSubject() => user?.Subject;
        public AuthenticatedUser? GetCurrentUser() => user;
        public AuthenticatedUser GetRequiredUser() => user ?? throw new UnauthorizedAccessException();
    }

    private sealed class StubComplianceSettingsProvider(ComplianceSettings settings) : IComplianceSettingsProvider
    {
        public ComplianceSettings GetSettings() => settings;
    }

    private sealed class RecordingOutbox : IIntegrationEventOutbox
    {
        public List<IIntegrationEvent> Persisted { get; } = [];
        public void Enqueue(IIntegrationEvent integrationEvent) => Persisted.Add(integrationEvent);
        public IReadOnlyList<IIntegrationEvent> Drain() => [];
        public Task PersistImmediateAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
        {
            Persisted.Add(integrationEvent);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingDomainEventDispatcher : IDomainEventDispatcher
    {
        public List<IDomainEvent> Events { get; } = [];
        public Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default)
        {
            Events.AddRange(domainEvents);
            return Task.CompletedTask;
        }
    }
}

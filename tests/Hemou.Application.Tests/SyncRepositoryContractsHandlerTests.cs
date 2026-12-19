using System.Text;
using Hemou.Application.Common;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.SharedKernel;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hemou.Application.Tests;

public sealed class SyncRepositoryContractsHandlerTests
{
    private const string MainPath = "api/openapi.yaml";
    private const string DependencyPath = "api/schemas/pet.yaml";
    private static readonly Guid RepositoryId = Guid.NewGuid();
    private static readonly string Commit = new('c', 40);
    private static readonly string HashA = new('a', 64);
    private static readonly string HashB = new('b', 64);
    private static readonly byte[] MainContent = Encoding.UTF8.GetBytes("openapi: 3.1.0\ninfo:\n  title: Pets\n");

    [Fact]
    public async Task DependencyFingerprintChange_ReindexesContract_EvenWhenMainFileIsUnchanged()
    {
        var fixture = new Fixture();
        var contract = fixture.SeedContract(dependencyHash: HashA);
        fixture.Bundle([new(MainPath, HashA, MainContent), new(DependencyPath, HashB, Encoding.UTF8.GetBytes("type: object"))]);

        var outcome = await fixture.HandleAsync(aclVersion: 1, [Modified(DependencyPath)]);

        Assert.Equal(1, outcome.IndexedCount);
        var indexed = Assert.IsType<ApiContractIndexedV1>(Assert.Single(fixture.Outbox.Events));
        Assert.Equal(contract.Id.Value, indexed.ApiContractId);
        Assert.Equal(contract.DependencyFingerprint.Value, indexed.DependencyFingerprint);
        Assert.Equal("{\"kind\":\"unknown\"}", Assert.Single(indexed.Operations).EffectiveAuthJson);
        Assert.False(contract.RequiresReindex(HashA, Fingerprint(HashB)));
    }

    [Fact]
    public async Task UnchangedFingerprint_DoesNotEmitIndexedEvent()
    {
        var fixture = new Fixture();
        fixture.SeedContract(dependencyHash: HashA);
        fixture.Bundle([new(MainPath, HashA, MainContent), new(DependencyPath, HashA, Encoding.UTF8.GetBytes("type: object"))]);

        var outcome = await fixture.HandleAsync(aclVersion: 1, [Modified("src/readme.json")]);

        Assert.Equal(0, outcome.IndexedCount);
        Assert.Empty(fixture.Outbox.Events);
    }

    [Fact]
    public async Task DeletedContractFile_EmitsRemovedEvent()
    {
        var fixture = new Fixture();
        var contract = fixture.SeedContract(dependencyHash: HashA);
        fixture.Bundle([]);

        var outcome = await fixture.HandleAsync(aclVersion: 1, [new GitSyncedFile(MainPath, GitSyncFileChangeKind.Deleted, null, null, 0, null)]);

        Assert.Equal(1, outcome.RemovedCount);
        var removed = Assert.IsType<ApiContractRemovedV1>(Assert.Single(fixture.Outbox.Events));
        Assert.Equal(contract.Id.Value, removed.ApiContractId);
        Assert.Contains(contract, fixture.Repository.Removed);
    }

    [Fact]
    public async Task AclOnlyChange_EmitsAclChangedEvent_WithoutParsing()
    {
        var fixture = new Fixture();
        var contract = fixture.SeedContract(dependencyHash: HashA);

        var outcome = await fixture.HandleAsync(aclVersion: 2, []);

        Assert.Equal(1, outcome.AclUpdatedCount);
        var aclChanged = Assert.IsType<ApiContractAclChangedV1>(Assert.Single(fixture.Outbox.Events));
        Assert.Equal([contract.Id.Value], aclChanged.ApiContractIds);
        Assert.Equal(2, aclChanged.AclVersion);
        Assert.Equal(["role:ops"], aclChanged.AllowedPrincipals);
        Assert.Equal(0, fixture.Parser.CallCount);
        Assert.Equal(0, fixture.BundleProvider.CallCount);
        Assert.Equal(2, contract.AclVersion);
    }

    [Fact]
    public async Task ParseFailure_KeepsPriorContractUntouched()
    {
        var fixture = new Fixture();
        var contract = fixture.SeedContract(dependencyHash: HashA);
        fixture.Bundle([new(MainPath, HashB, MainContent)]);
        fixture.Parser.NextResult = ApiContractParseResult.Failure(ApiContractParseFailureKind.Malformed, "bad yaml");

        var outcome = await fixture.HandleAsync(aclVersion: 1, [Modified(MainPath)]);

        Assert.Equal(1, outcome.FailedCount);
        Assert.Empty(fixture.Outbox.Events);
        Assert.Equal(HashA, contract.FileHash);
        Assert.Single(contract.Operations);
    }

    private static GitSyncedFile Modified(string path) =>
        new(path, GitSyncFileChangeKind.Modified, HashB, "yaml", 1, Encoding.UTF8.GetBytes("x"));

    private static DependencyFingerprint Fingerprint(string dependencyHash) =>
        DependencyFingerprint.Compute([new(MainPath, HashA), new(DependencyPath, dependencyHash)]);

    private static ApiContractDefinition Definition() =>
        new(
            ContractKind.OpenApi,
            new ContractVersion("3.1.0", "1.0"),
            "Pets",
            [],
            [new ApiOperationDescriptor(ApiOperationKind.HttpEndpoint, "listPets", "GET", "/pets", null, null, null, EffectiveAuthRequirement.Unknown)]);

    private sealed class Fixture
    {
        public InMemoryContractRepository Repository { get; } = new();
        public RecordingOutbox Outbox { get; } = new();
        public FakeBundleProvider BundleProvider { get; } = new();
        public FakeParser Parser { get; } = new();

        public ApiContract SeedContract(string dependencyHash)
        {
            var contract = ApiContract.Rehydrate(
                ApiContractId.New(),
                RepoId.From(RepositoryId),
                "pets-repo",
                RelativePath.Parse(MainPath),
                CommitSha.Parse(Commit),
                HashA,
                Fingerprint(dependencyHash),
                Definition(),
                AccessControlList.Create([Principal.Parse("role:dev")]),
                1,
                DateTimeOffset.UtcNow);
            Repository.Contracts.Add(contract);
            return contract;
        }

        public void Bundle(IEnumerable<ContractSnapshotFile> files) =>
            BundleProvider.Bundle = new ContractSnapshotBundle(RepositoryId, Commit, files);

        public async Task<SyncRepositoryContractsOutcome> HandleAsync(long aclVersion, IReadOnlyList<GitSyncedFile> changedFiles)
        {
            var handler = new SyncRepositoryContractsHandler(
                Repository,
                BundleProvider,
                [Parser],
                Outbox,
                NullLogger<SyncRepositoryContractsHandler>.Instance);
            var principals = aclVersion == 1 ? new[] { "role:dev" } : ["role:ops"];
            var result = await handler.Handle(
                new SyncRepositoryContractsCommand(RepositoryId, "pets-repo", Commit, principals, aclVersion, changedFiles, "system:test", "corr"),
                CancellationToken.None);
            Assert.True(result.IsSuccess);
            return result.Value;
        }
    }

    private sealed class FakeParser : IApiContractParser
    {
        public ContractKind Kind => ContractKind.OpenApi;
        public int CallCount { get; private set; }
        public ApiContractParseResult? NextResult { get; set; }

        public Task<ApiContractParseResult> ParseAsync(ContractSnapshotBundle bundle, string relativePath, CancellationToken cancellationToken = default)
        {
            CallCount++;
            var resolved = bundle.Paths.Order(StringComparer.Ordinal)
                .Select(p => bundle.TryGetFile(p, out var f) ? new ResolvedContractFile(p, f.FileHash) : null!)
                .ToArray();
            return Task.FromResult(NextResult ?? ApiContractParseResult.Success(Definition(), resolved));
        }
    }

    private sealed class FakeBundleProvider : IContractSnapshotBundleProvider
    {
        public ContractSnapshotBundle Bundle { get; set; } = new(null, null, []);
        public int CallCount { get; private set; }

        public Task<ContractSnapshotBundle> BuildAsync(Guid repositoryId, string commitSha, IReadOnlyList<GitSyncedFile> changedFiles, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(Bundle);
        }
    }

    private sealed class InMemoryContractRepository : IApiContractRepository
    {
        public List<ApiContract> Contracts { get; } = [];
        public List<ApiContract> Removed { get; } = [];

        public Task<ApiContract?> GetByPathAsync(RepoId repositoryId, RelativePath relativePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(Contracts.FirstOrDefault(c => c.RelativePath == relativePath));

        public Task<IReadOnlyList<ApiContract>> ListByRepositoryAsync(RepoId repositoryId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApiContract>>(Contracts.ToArray());

        public void Add(ApiContract contract) => Contracts.Add(contract);

        public void Remove(ApiContract contract)
        {
            Contracts.Remove(contract);
            Removed.Add(contract);
        }
    }

    private sealed class RecordingOutbox : IIntegrationEventOutbox
    {
        public List<IIntegrationEvent> Events { get; } = [];

        public void Enqueue(IIntegrationEvent integrationEvent) => Events.Add(integrationEvent);

        public IReadOnlyList<IIntegrationEvent> Drain() => Events.ToArray();

        public Task PersistImmediateAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
        {
            Events.Add(integrationEvent);
            return Task.CompletedTask;
        }
    }
}

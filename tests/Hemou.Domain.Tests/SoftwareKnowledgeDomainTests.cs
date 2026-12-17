using Hemou.Domain.SoftwareKnowledge;
using Hemou.SharedKernel;

namespace Hemou.Domain.Tests;

public sealed class SoftwareKnowledgeDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RemoteUrl_RejectsEmbeddedCredentials_AndAcceptsCredentialFreeUrls()
    {
        Assert.Throws<ArgumentException>(() => RemoteUrl.Parse("https://user:secret@github.com/org/repo.git"));
        Assert.Throws<ArgumentException>(() => RemoteUrl.Parse("https://ghp_token123@github.com/org/repo.git"));
        Assert.Throws<ArgumentException>(() => RemoteUrl.Parse("ssh://git@github.com/org/repo.git"));

        var httpsUrl = RemoteUrl.Parse("https://github.com/org/repo.git");
        Assert.Equal("https://github.com/org/repo.git", httpsUrl.Value);

        var fileUrl = RemoteUrl.Parse("file:///D:/repos/sample.git");
        Assert.Equal("file:///D:/repos/sample.git", fileUrl.Value);
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef01234567")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void CommitSha_Accepts40And64Hex(string raw)
    {
        var sha = CommitSha.Parse(raw.ToUpperInvariant());
        Assert.Equal(raw.ToLowerInvariant(), sha.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void CommitSha_RejectsInvalidValues(string raw)
    {
        Assert.Throws<ArgumentException>(() => CommitSha.Parse(raw));
    }

    [Fact]
    public void LineRange_EnforcesStartAtLeast1_AndStartNotExceedingEnd()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LineRange(0, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LineRange(10, 9));

        var single = new LineRange(5, 5);
        Assert.Equal(5, single.StartLine);
        Assert.Equal(5, single.EndLine);
    }

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("src/../../secret.txt")]
    [InlineData("./file.cs")]
    [InlineData("/etc/passwd")]
    [InlineData(@"C:\Windows\win.ini")]
    public void RelativePath_RejectsTraversalAndAbsolutePaths(string raw)
    {
        Assert.Throws<ArgumentException>(() => RelativePath.Parse(raw));
    }

    [Fact]
    public void RelativePath_NormalizesBackslashes()
    {
        var path = RelativePath.Parse(@"src\Orders\Order.cs");
        Assert.Equal("src/Orders/Order.cs", path.Value);
    }

    [Fact]
    public void Repository_RecordSync_DetectsCommitVsAclOnlyChanges()
    {
        var acl1 = AccessControlList.Create([Principal.Parse("role:dev"), Principal.Parse("user:alice")]);
        var acl2 = AccessControlList.Create([Principal.Parse("role:dev")]);
        var repo = Repository.Create(
            RepoId.New(),
            "order-service",
            RemoteUrl.Parse("https://git.example.com/org/order-service.git"),
            BranchName.Parse("main"),
            acl1,
            Now);
        Assert.Equal(1, repo.AclVersion);

        var commit1 = CommitSha.Parse(new string('a', 40));
        var outcome1 = repo.RecordSync(commit1, acl1, Now.AddMinutes(1));
        Assert.Equal(RepositorySyncChange.CommitSynced, outcome1);
        Assert.Single(repo.DomainEvents);
        Assert.IsType<RepositorySynced>(repo.DomainEvents.Single());
        repo.ClearDomainEvents();

        // Same commit, same ACL (different order) -> None
        var acl1Reordered = AccessControlList.Create([Principal.Parse("user:alice"), Principal.Parse("role:dev")]);
        var outcome2 = repo.RecordSync(commit1, acl1Reordered, Now.AddMinutes(2));
        Assert.Equal(RepositorySyncChange.None, outcome2);
        Assert.Equal(1, repo.AclVersion);
        Assert.Empty(repo.DomainEvents);

        // Same commit, revoked principal -> AclOnly
        var outcome3 = repo.RecordSync(commit1, acl2, Now.AddMinutes(3));
        Assert.Equal(RepositorySyncChange.AclOnly, outcome3);
        Assert.Equal(2, repo.AclVersion);
        var aclEvent = Assert.IsType<RepositoryAclChanged>(repo.DomainEvents.Single());
        Assert.Equal(["role:dev"], aclEvent.AllowedPrincipals);
        repo.ClearDomainEvents();

        // New commit + new ACL -> CommitSynced + both events
        var commit2 = CommitSha.Parse(new string('b', 40));
        var outcome4 = repo.RecordSync(commit2, acl1, Now.AddMinutes(4));
        Assert.Equal(RepositorySyncChange.CommitSynced, outcome4);
        Assert.Equal(3, repo.AclVersion);
        Assert.Equal(2, repo.DomainEvents.Count);
        Assert.Contains(repo.DomainEvents, e => e is RepositorySynced);
        Assert.Contains(repo.DomainEvents, e => e is RepositoryAclChanged);
    }

    [Fact]
    public void CodeUnit_InheritsRepositoryAcl_AndRaisesIndexedAndRemovedEvents()
    {
        var repoId = RepoId.New();
        var initialAcl = AccessControlList.Create([Principal.Parse("role:dev"), Principal.Parse("user:alice")]);
        var unit = CodeUnit.Create(
            CodeUnitId.New(),
            repoId,
            RelativePath.Parse("src/Order.cs"),
            "csharp",
            new string('d', 64),
            CommitSha.Parse(new string('a', 40)),
            25,
            initialAcl,
            [new SymbolDescriptor(SymbolKind.Class, "Orders.Order", "public sealed class Order", new LineRange(1, 25))],
            Now);

        Assert.IsType<CodeUnitIndexed>(Assert.Single(unit.DomainEvents));
        unit.ClearDomainEvents();

        var revokedAcl = AccessControlList.Create([Principal.Parse("role:dev")]);
        unit.ApplyAcl(revokedAcl, Now.AddMinutes(1));
        Assert.False(unit.AccessControlList.IsAllowed([Principal.Parse("user:alice")]));
        Assert.True(unit.AccessControlList.IsAllowed([Principal.Parse("role:dev")]));

        unit.MarkRemoved(Now.AddMinutes(2));
        Assert.IsType<CodeUnitRemoved>(Assert.Single(unit.DomainEvents));
    }
}

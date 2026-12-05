using Hemou.Domain.Knowledge;
using Hemou.SharedKernel;

namespace Hemou.Domain.Tests;

public sealed class DocumentTests
{
    private static readonly BlobHash SampleBlob = BlobHash.Parse(new string('a', 64));
    private static readonly ContentHash SampleContent = ContentHash.Parse(new string('b', 64));
    private static readonly AccessControlList SampleAcl = AccessControlList.Create([new Principal(PrincipalKind.Group, "engineering")]);

    [Fact]
    public void StoreAtL0_NullAcl_Throws_AndEmptyAclRejected()
    {
        Assert.Throws<ArgumentException>(() => AccessControlList.Create([]));
        Assert.Throws<ArgumentNullException>(() => Document.StoreAtL0(
            Guid.NewGuid(), "docs-dev", "a.md", "A", "a.md", ".md", "text/markdown",
            MimeType.Parse("text/markdown"), ByteSize.From(10), SampleBlob, SampleContent, null!));
    }

    [Fact]
    public void UpdateMetadata_WithAclKey_ThrowsAndDoesNotMutateAcl()
    {
        var doc = CreateSample();

        Assert.Throws<InvalidOperationException>(() =>
            doc.UpdateMetadata(new Dictionary<string, string> { ["allowed_principals"] = "role:admin" }));
        Assert.Throws<InvalidOperationException>(() =>
            doc.UpdateMetadata(new Dictionary<string, string> { ["ACL"] = "role:admin" }));

        Assert.Equal([new Principal(PrincipalKind.Group, "engineering")], doc.Acl.AllowedPrincipals);
    }

    [Fact]
    public void IllegalStatusAndLevelTransitions_Throw()
    {
        var doc = CreateSample();

        // Cannot jump from L0Stored directly to Indexed without parsing
        Assert.Throws<InvalidOperationException>(() => doc.MarkIndexed("qwen3-embedding:0.6b", "docs"));

        doc.MarkUnsupported("Unsupported format");
        Assert.Throws<InvalidOperationException>(() => doc.MarkIndexed("qwen3-embedding:0.6b", "docs"));

        doc.MarkDeleted();
        Assert.Throws<InvalidOperationException>(() => doc.MarkParsed("Markdig", "1.0.0"));
        Assert.Throws<InvalidOperationException>(() => doc.UpdateAcl(SampleAcl));
        Assert.Throws<InvalidOperationException>(() => doc.MarkDeleted());
    }

    [Fact]
    public void UpdateAcl_WhenUnchanged_IsNoOp_WhenChanged_RaisesDomainEvent()
    {
        var doc = CreateSample();
        doc.ClearDomainEvents();

        var changedSame = doc.UpdateAcl(AccessControlList.Create([new Principal(PrincipalKind.Group, "engineering")]));
        Assert.False(changedSame);
        Assert.Empty(doc.DomainEvents);

        var changedNew = doc.UpdateAcl(AccessControlList.Create([new Principal(PrincipalKind.Group, "qa")]));
        Assert.True(changedNew);
        var evt = Assert.Single(doc.DomainEvents);
        Assert.IsType<DocumentAclUpdated>(evt);
    }

    [Fact]
    public void StoreChildAtL0_CopiesParentAcl_AndRejectsWidening()
    {
        var parentId = Guid.NewGuid();
        var parentAcl = AccessControlList.Create([
            new Principal(PrincipalKind.Group, "engineering"),
            new Principal(PrincipalKind.User, "alice")
        ]);

        var child = Document.StoreChildAtL0(
            Guid.NewGuid(),
            parentId,
            parentAcl,
            "docs-dev",
            "archive.zip!/readme.md",
            "readme",
            "readme.md",
            ".md",
            "text/markdown",
            MimeType.Parse("text/markdown"),
            ByteSize.From(50),
            SampleBlob,
            SampleContent);

        Assert.Equal(parentId, child.ParentDocumentId);
        Assert.Equal(parentAcl.AllowedPrincipals.ToHashSet(), child.Acl.AllowedPrincipals.ToHashSet());

        // Narrowing (subset of parent) is permitted
        var narrowedAcl = AccessControlList.Create([new Principal(PrincipalKind.User, "alice")]);
        var narrowedChild = Document.StoreChildAtL0(
            Guid.NewGuid(),
            parentId,
            parentAcl,
            "docs-dev",
            "archive.zip!/secret.md",
            "secret",
            "secret.md",
            ".md",
            "text/markdown",
            MimeType.Parse("text/markdown"),
            ByteSize.From(50),
            SampleBlob,
            SampleContent,
            narrowedAcl);
        Assert.Single(narrowedChild.Acl.AllowedPrincipals);

        // Widening beyond parent ACL must be rejected
        var widenedAcl = AccessControlList.Create([
            new Principal(PrincipalKind.Group, "engineering"),
            new Principal(PrincipalKind.Role, "everyone")
        ]);
        Assert.Throws<InvalidOperationException>(() => Document.StoreChildAtL0(
            Guid.NewGuid(),
            parentId,
            parentAcl,
            "docs-dev",
            "archive.zip!/wide.md",
            "wide",
            "wide.md",
            ".md",
            "text/markdown",
            MimeType.Parse("text/markdown"),
            ByteSize.From(50),
            SampleBlob,
            SampleContent,
            widenedAcl));
    }

    private static Document CreateSample() =>
        Document.StoreAtL0(
            Guid.NewGuid(),
            "docs-dev",
            "guide.md",
            "Guide",
            "guide.md",
            ".md",
            "text/markdown",
            MimeType.Parse("text/markdown"),
            ByteSize.From(120),
            SampleBlob,
            SampleContent,
            SampleAcl);
}

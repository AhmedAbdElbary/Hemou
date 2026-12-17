using Hemou.Domain.Knowledge;

namespace Hemou.Domain.Tests;

public sealed class StoredBlobTests
{
    private static readonly BlobHash ValidHash = BlobHash.Parse(new string('a', 64));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("../../etc/passwd")]
    public void BlobHash_Parse_RejectsInvalidHashes(string raw)
    {
        Assert.Throws<ArgumentException>(() => BlobHash.Parse(raw));
    }

    [Fact]
    public void ByteSize_Negative_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ByteSize.From(-1));
    }

    [Fact]
    public void MimeType_NormalizesLowercaseAndTrims()
    {
        var mime = MimeType.Parse("  Application/PDF  ");
        Assert.Equal("application/pdf", mime.Value);
    }

    [Fact]
    public void StoredBlob_Create_RaisesBlobStoredDomainEvent()
    {
        var blob = StoredBlob.Create(ValidHash, ByteSize.From(42), MimeType.Parse("application/pdf"));

        var domainEvent = Assert.Single(blob.DomainEvents);
        var stored = Assert.IsType<BlobStored>(domainEvent);
        Assert.Equal(ValidHash, stored.Hash);
        Assert.Equal(42, stored.Size.Value);
        Assert.Equal(1, blob.ReferenceCount);
    }

    [Fact]
    public void StoredBlob_RefCountInvariants_PreventDeleteWhileReferenced_AndFloorAtZero()
    {
        var blob = StoredBlob.Create(ValidHash, ByteSize.From(10), MimeType.Parse("text/plain"));
        blob.AddReference();
        Assert.Equal(2, blob.ReferenceCount);
        Assert.False(blob.CanBeDeleted);
        Assert.True(blob.EnsureCanBeDeleted().IsFailure);

        blob.RemoveReference();
        Assert.Equal(1, blob.ReferenceCount);
        Assert.True(blob.EnsureCanBeDeleted().IsFailure);

        blob.RemoveReference();
        Assert.Equal(0, blob.ReferenceCount);
        Assert.True(blob.CanBeDeleted);
        Assert.True(blob.EnsureCanBeDeleted().IsSuccess);

        blob.RemoveReference();
        Assert.Equal(0, blob.ReferenceCount);
    }
}

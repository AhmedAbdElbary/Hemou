using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge;

public sealed class StoredBlob : AggregateRoot<BlobHash>
{
    private StoredBlob() : base(default!)
    {
        Size = default!;
        MimeType = default!;
    }

    private StoredBlob(
        BlobHash hash,
        ByteSize size,
        MimeType mimeType,
        int referenceCount,
        DateTimeOffset nowUtc) : base(hash)
    {
        Size = size;
        MimeType = mimeType;
        ReferenceCount = referenceCount;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public ByteSize Size { get; private set; }
    public MimeType MimeType { get; private set; }
    public int ReferenceCount { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public bool CanBeDeleted => ReferenceCount == 0;

    public static StoredBlob Create(
        BlobHash hash,
        ByteSize size,
        MimeType mimeType,
        int initialReferenceCount = 1,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(hash);
        ArgumentNullException.ThrowIfNull(size);
        ArgumentNullException.ThrowIfNull(mimeType);

        if (initialReferenceCount < 0)
            throw new ArgumentOutOfRangeException(nameof(initialReferenceCount), "Reference count cannot be negative.");

        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        var blob = new StoredBlob(hash, size, mimeType, initialReferenceCount, timestamp);
        blob.RaiseDomainEvent(new BlobStored(hash, size, mimeType, timestamp));
        return blob;
    }

    public void AddReference(DateTimeOffset? nowUtc = null)
    {
        ReferenceCount++;
        UpdatedAtUtc = nowUtc ?? DateTimeOffset.UtcNow;
    }

    public void RemoveReference(DateTimeOffset? nowUtc = null)
    {
        if (ReferenceCount > 0)
            ReferenceCount--;

        UpdatedAtUtc = nowUtc ?? DateTimeOffset.UtcNow;
    }

    public Result EnsureCanBeDeleted() =>
        CanBeDeleted
            ? Result.Success()
            : Result.Failure(new DomainError(
                "blob.still_referenced",
                "Cannot delete a blob while it is referenced by one or more documents."));
}

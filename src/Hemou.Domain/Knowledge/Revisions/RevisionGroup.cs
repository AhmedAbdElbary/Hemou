using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge.Revisions;

public sealed class RevisionGroup : AggregateRoot<Guid>
{
    private RevisionGroup() : base(Guid.Empty)
    {
        IdentityKey = default!;
        DocumentType = string.Empty;
    }

    private RevisionGroup(
        Guid id,
        RevisionIdentityKey identityKey,
        string documentType,
        DateTimeOffset nowUtc) : base(id)
    {
        IdentityKey = identityKey;
        DocumentType = documentType;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
        Version = 1;
    }

    public RevisionIdentityKey IdentityKey { get; private set; }
    public string DocumentType { get; private set; }
    public Guid? CurrentDocumentId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public int Version { get; private set; }

    public static RevisionGroup Create(
        Guid id,
        RevisionIdentityKey identityKey,
        string documentType,
        DateTimeOffset? nowUtc = null)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("RevisionGroup Id cannot be empty.", nameof(id));
        ArgumentNullException.ThrowIfNull(identityKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentType);

        return new RevisionGroup(id, identityKey, documentType.Trim(), nowUtc ?? DateTimeOffset.UtcNow);
    }

    public bool AssignCurrent(Guid? documentId, DateTimeOffset? nowUtc = null)
    {
        if (documentId == Guid.Empty)
            throw new ArgumentException("CurrentDocumentId cannot be Guid.Empty.", nameof(documentId));

        if (CurrentDocumentId == documentId)
            return false;

        var previous = CurrentDocumentId;
        CurrentDocumentId = documentId;
        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        UpdatedAtUtc = timestamp;
        Version++;

        RaiseDomainEvent(new RevisionCurrentChanged(Id, IdentityKey.Value, previous, documentId, timestamp));
        return true;
    }
}

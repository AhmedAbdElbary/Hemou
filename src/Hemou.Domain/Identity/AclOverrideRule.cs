using Hemou.SharedKernel;

namespace Hemou.Domain.Identity;

public sealed record AclOverrideRule
{
    public AclOverrideRule(
        Guid documentId,
        IReadOnlyCollection<Principal> allowedPrincipals,
        string updatedBySubject,
        DateTimeOffset updatedAtUtc)
    {
        if (documentId == Guid.Empty)
            throw new ArgumentException("DocumentId cannot be empty.", nameof(documentId));
        if (allowedPrincipals is null || allowedPrincipals.Count == 0)
            throw new ArgumentException("ACL override must specify at least one principal.", nameof(allowedPrincipals));
        if (string.IsNullOrWhiteSpace(updatedBySubject))
            throw new ArgumentException("UpdatedBySubject cannot be empty.", nameof(updatedBySubject));

        DocumentId = documentId;
        AllowedPrincipals = allowedPrincipals.Distinct().ToArray();
        UpdatedBySubject = updatedBySubject.Trim();
        UpdatedAtUtc = updatedAtUtc;
    }

    public Guid DocumentId { get; }
    public IReadOnlyList<Principal> AllowedPrincipals { get; }
    public string UpdatedBySubject { get; }
    public DateTimeOffset UpdatedAtUtc { get; }
}

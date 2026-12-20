namespace Hemou.Domain.SoftwareKnowledge;

public sealed record ContractVersion
{
    public ContractVersion(string specVersion, string? documentVersion)
    {
        if (string.IsNullOrWhiteSpace(specVersion))
            throw new ArgumentException("Spec version cannot be empty.", nameof(specVersion));

        SpecVersion = specVersion.Trim();
        DocumentVersion = string.IsNullOrWhiteSpace(documentVersion) ? null : documentVersion.Trim();
    }

    public string SpecVersion { get; }
    public string? DocumentVersion { get; }
}
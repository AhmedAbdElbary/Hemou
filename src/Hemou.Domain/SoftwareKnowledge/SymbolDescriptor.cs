namespace Hemou.Domain.SoftwareKnowledge;

public sealed record SymbolDescriptor
{
    public SymbolDescriptor(
        SymbolKind kind,
        string fullyQualifiedName,
        string signature,
        LineRange lineRange,
        string? docComment = null)
    {
        if (string.IsNullOrWhiteSpace(fullyQualifiedName))
            throw new ArgumentException("FullyQualifiedName cannot be empty.", nameof(fullyQualifiedName));

        if (string.IsNullOrWhiteSpace(signature))
            throw new ArgumentException("Signature cannot be empty.", nameof(signature));

        ArgumentNullException.ThrowIfNull(lineRange);

        Kind = kind;
        FullyQualifiedName = fullyQualifiedName.Trim();
        Signature = signature.Trim();
        LineRange = lineRange;
        DocComment = string.IsNullOrWhiteSpace(docComment) ? null : docComment.Trim();
    }

    public SymbolKind Kind { get; }
    public string FullyQualifiedName { get; }
    public string Signature { get; }
    public LineRange LineRange { get; }
    public string? DocComment { get; }
}

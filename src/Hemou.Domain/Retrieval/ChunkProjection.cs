namespace Hemou.Domain.Retrieval;

public sealed class ChunkProjection
{
    private ChunkProjection(
        Guid id,
        Guid documentId,
        int ordinal,
        string content,
        ChunkLocator locator,
        float[] embedding,
        string embeddingModel,
        string ftsConfig,
        IReadOnlyCollection<string> allowedPrincipals,
        string documentType,
        bool isCurrentRevision,
        string indexProfile,
        int tokenCount)
    {
        Id = id;
        DocumentId = documentId;
        Ordinal = ordinal;
        Content = content;
        Locator = locator;
        Embedding = embedding;
        EmbeddingModel = embeddingModel;
        FtsConfig = ftsConfig;
        AllowedPrincipals = allowedPrincipals;
        DocumentType = documentType;
        IsCurrentRevision = isCurrentRevision;
        IndexProfile = indexProfile;
        TokenCount = tokenCount;
    }

    public Guid Id { get; }
    public Guid DocumentId { get; }
    public int Ordinal { get; }
    public string Content { get; }
    public ChunkLocator Locator { get; }
    public float[] Embedding { get; }
    public string EmbeddingModel { get; }
    public string FtsConfig { get; }
    public IReadOnlyCollection<string> AllowedPrincipals { get; }
    public string DocumentType { get; }
    public bool IsCurrentRevision { get; }
    public string IndexProfile { get; }
    public int TokenCount { get; }

    public static ChunkProjection Create(
        Guid id,
        Guid documentId,
        int ordinal,
        string content,
        ChunkLocator locator,
        float[] embedding,
        IndexProfile profile,
        IReadOnlyCollection<string> allowedPrincipals,
        int tokenCount,
        string documentType = "Generic",
        bool isCurrentRevision = true)
    {
        ArgumentNullException.ThrowIfNull(locator);
        ArgumentNullException.ThrowIfNull(embedding);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(allowedPrincipals);

        if (embedding.Length != profile.EmbeddingDimensions)
            throw new ArgumentException(
                $"Embedding vector length {embedding.Length} does not match profile '{profile.Name}' dimensions ({profile.EmbeddingDimensions}).",
                nameof(embedding));

        if (allowedPrincipals.Count == 0)
            throw new ArgumentException("AllowedPrincipals cannot be empty (deny-by-default).", nameof(allowedPrincipals));

        if (tokenCount < 0)
            throw new ArgumentOutOfRangeException(nameof(tokenCount), "TokenCount cannot be negative.");

        return new ChunkProjection(
            id,
            documentId,
            ordinal,
            content,
            locator,
            embedding,
            profile.EmbeddingModel,
            profile.FullTextConfig,
            allowedPrincipals,
            string.IsNullOrWhiteSpace(documentType) ? "Generic" : documentType,
            isCurrentRevision,
            profile.Name,
            tokenCount);
    }
}

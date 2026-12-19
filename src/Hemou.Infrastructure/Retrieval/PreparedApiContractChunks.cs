namespace Hemou.Infrastructure.Retrieval;

/// <summary>
/// Token-capped chunk texts and their embeddings for one <c>ApiContractIndexedV1</c>, computed before the write transaction.
/// </summary>
internal sealed record PreparedApiContractChunks(string[] Texts, IReadOnlyList<float[]> Vectors);

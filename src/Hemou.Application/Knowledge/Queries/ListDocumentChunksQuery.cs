using Hemou.Application.Retrieval.Contracts;
using Mediator;

namespace Hemou.Application.Knowledge.Queries;

public sealed record ListDocumentChunksQuery(
    Guid DocumentId,
    IReadOnlyCollection<string> CallerPrincipals) : IQuery<IReadOnlyList<DocumentChunkDto>?>;

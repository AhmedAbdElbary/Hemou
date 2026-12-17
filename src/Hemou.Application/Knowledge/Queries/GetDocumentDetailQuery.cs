using Mediator;

namespace Hemou.Application.Knowledge.Queries;

public sealed record GetDocumentDetailQuery(
    Guid DocumentId,
    IReadOnlyCollection<string> CallerPrincipals) : IQuery<DocumentDetailDto?>;

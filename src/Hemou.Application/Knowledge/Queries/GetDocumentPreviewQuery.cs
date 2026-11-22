using Mediator;

namespace Hemou.Application.Knowledge.Queries;

public sealed record GetDocumentPreviewQuery(
    Guid DocumentId,
    IReadOnlyCollection<string> CallerPrincipals) : IQuery<DocumentPreviewDto?>;

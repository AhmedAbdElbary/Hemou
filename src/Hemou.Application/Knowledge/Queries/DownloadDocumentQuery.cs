using Mediator;

namespace Hemou.Application.Knowledge.Queries;

public sealed record DownloadDocumentQuery(
    Guid DocumentId,
    IReadOnlyCollection<string> CallerPrincipals) : IQuery<DocumentDownloadDto?>;

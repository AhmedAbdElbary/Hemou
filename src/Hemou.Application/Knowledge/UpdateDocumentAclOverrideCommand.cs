using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Knowledge;

public sealed record UpdateDocumentAclOverrideCommand(
    Guid DocumentId,
    IReadOnlyList<string> AllowedPrincipals,
    string UpdatedBySubject) : ICommand<Result>, ITransactionalCommand;

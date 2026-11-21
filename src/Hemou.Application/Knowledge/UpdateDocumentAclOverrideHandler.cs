using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Knowledge;

public sealed class UpdateDocumentAclOverrideHandler(
    IDocumentRepository documentRepository,
    IRetrievalProjectionWriter projectionWriter,
    IUnitOfWork unitOfWork,
    ILogger<UpdateDocumentAclOverrideHandler> logger)
    : ICommandHandler<UpdateDocumentAclOverrideCommand, Result>
{
    public async ValueTask<Result> Handle(
        UpdateDocumentAclOverrideCommand command,
        CancellationToken cancellationToken)
    {
        if (command.AllowedPrincipals is null || command.AllowedPrincipals.Count == 0)
        {
            return Result.Failure(new DomainError(
                "Document.InvalidAcl",
                "At least one allowed principal is required."));
        }

        var document = await documentRepository.GetAsync(command.DocumentId, cancellationToken);
        if (document is null)
        {
            return Result.Failure(new DomainError(
                "Document.NotFound",
                $"Document '{command.DocumentId}' was not found."));
        }

        Principal[] principals;
        try
        {
            principals = command.AllowedPrincipals
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(Principal.Parse)
                .Distinct()
                .ToArray();
        }
        catch (ArgumentException ex)
        {
            return Result.Failure(new DomainError("Document.InvalidAcl", ex.Message));
        }

        if (principals.Length == 0)
        {
            return Result.Failure(new DomainError(
                "Document.InvalidAcl",
                "At least one valid principal is required."));
        }

        var newAcl = AccessControlList.Create(principals);
        var now = DateTimeOffset.UtcNow;
        var changed = document.UpdateAcl(newAcl, now);

        if (changed)
        {
            var principalStrings = newAcl.AllowedPrincipals.Select(p => p.ToString()).ToArray();
            await projectionWriter.UpdateDocumentAclAsync(document.Id, principalStrings, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        logger.LogInformation(
            "Audit: DocumentAclOverride DocumentId={DocumentId} UpdatedBy={UpdatedBySubject} Changed={Changed} PrincipalCount={PrincipalCount}",
            document.Id,
            command.UpdatedBySubject,
            changed,
            newAcl.AllowedPrincipals.Count);

        return Result.Success();
    }
}

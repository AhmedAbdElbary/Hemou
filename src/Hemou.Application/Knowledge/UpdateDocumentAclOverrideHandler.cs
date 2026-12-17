using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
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
    ILogger<UpdateDocumentAclOverrideHandler> logger,
    IIntegrationEventOutbox? outbox = null)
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
        var changed = document.ApplyAclOverride(newAcl, command.UpdatedBySubject, now);

        if (changed)
        {
            var principalStrings = newAcl.AllowedPrincipals.Select(p => p.ToString()).ToArray();
            await projectionWriter.UpdateDocumentAclAsync(document.Id, principalStrings, cancellationToken);
            await PropagateAclToDescendantsAsync(document.Id, newAcl, command.UpdatedBySubject, now, cancellationToken);
        }

        logger.LogInformation(
            "Audit: DocumentAclOverride DocumentId={DocumentId} UpdatedBy={UpdatedBySubject} Changed={Changed} PrincipalCount={PrincipalCount}",
            document.Id,
            command.UpdatedBySubject,
            changed,
            newAcl.AllowedPrincipals.Count);

        outbox?.Enqueue(new AdminChangeAuditedV1(
            Guid.NewGuid(),
            now,
            Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
            command.UpdatedBySubject,
            "DocumentAclOverride",
            $"document:{document.Id:D}",
            changed,
            newAcl.AllowedPrincipals.Count));

        return Result.Success();
    }

    private async Task PropagateAclToDescendantsAsync(
        Guid rootDocumentId,
        AccessControlList parentAcl,
        string updatedBySubject,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var queue = new Queue<(Guid ParentId, AccessControlList EffectiveParentAcl)>();
        queue.Enqueue((rootDocumentId, parentAcl));

        while (queue.Count > 0)
        {
            var (parentId, effectiveParentAcl) = queue.Dequeue();
            var children = await documentRepository.ListChildrenAsync(parentId, cancellationToken);
            foreach (var child in children)
            {
                var intersected = child.IsAclOverridden
                    ? child.Acl.AllowedPrincipals.Where(p => effectiveParentAcl.AllowedPrincipals.Contains(p)).ToArray()
                    : effectiveParentAcl.AllowedPrincipals.ToArray();
                var targetAcl = intersected.Length > 0
                    ? AccessControlList.Create(intersected)
                    : AccessControlList.Create(effectiveParentAcl.AllowedPrincipals);

                if (child.ApplyAclOverride(targetAcl, updatedBySubject, now))
                {
                    var childStrings = child.Acl.AllowedPrincipals.Select(p => p.ToString()).ToArray();
                    await projectionWriter.UpdateDocumentAclAsync(child.Id, childStrings, cancellationToken);
                }

                queue.Enqueue((child.Id, child.Acl));
            }
        }
    }
}

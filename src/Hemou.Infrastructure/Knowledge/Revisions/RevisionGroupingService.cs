using Hemou.Application.Knowledge.Revisions;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Review;
using Hemou.Domain.Knowledge.Revisions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Revisions;

public sealed class RevisionGroupingService(
    IRevisionGroupRepository revisionGroupRepository,
    IDocumentRepository documentRepository,
    IReviewItemRepository reviewItemRepository,
    IRetrievalProjectionWriter projectionWriter,
    IOptions<RevisionOptions> options) : IRevisionGroupingService
{
    public async Task<bool> GroupAndSyncRevisionAsync(
        Document document,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        var opts = options.Value;
        if (!opts.IdentityKeyRules.TryGetValue(document.DocumentType, out var idFieldName))
            return false;

        if (!document.Metadata.TryGetValue(idFieldName, out var rawDocIdentifier) ||
            string.IsNullOrWhiteSpace(rawDocIdentifier))
        {
            return false;
        }

        var identityKey = $"{document.DocumentType.Trim().ToUpperInvariant()}:{rawDocIdentifier.Trim().ToUpperInvariant()}";

        // Transaction-scoped advisory lock serializes concurrent revisions of the same identity key (AC-M2-10)
        await revisionGroupRepository.AcquireIdentityLockAsync(identityKey, cancellationToken);

        var group = await revisionGroupRepository.GetByIdentityKeyAsync(identityKey, cancellationToken);
        if (group is null)
        {
            group = RevisionGroup.Create(Guid.NewGuid(), new RevisionIdentityKey(identityKey), document.DocumentType);
            revisionGroupRepository.Add(group);
        }

        var comparator = new RevisionComparator(opts.Schemes);
        var rawRev = document.Metadata.TryGetValue("revision", out var revVal) ? revVal : null;
        var parsedRev = comparator.Parse(rawRev);

        var members = (await documentRepository.ListByRevisionGroupAsync(group.Id, cancellationToken)).ToList();
        if (members.All(m => m.Id != document.Id))
            members.Add(document);

        if (!parsedRev.IsRecognized)
        {
            // Unrecognized revision: NEVER auto-promoted to current; route to NeedsReview
            document.SetRevisionStatus(group.Id, rawRev, isCurrentRevision: false);
            await projectionWriter.UpdateRevisionStatusAsync(
                [document.Id],
                isCurrentRevision: false,
                document.DocumentType,
                cancellationToken);

            const string reason = "Unrecognized revision label.";
            if (!await reviewItemRepository.ExistsPendingAsync(document.Id, "revision", reason, cancellationToken))
                reviewItemRepository.Add(ReviewItem.CreatePending(Guid.NewGuid(), document.Id, "revision", reason));

            return true;
        }

        // Determine highest-ranked recognized revision among all group members
        Document? winner = null;
        foreach (var member in members)
        {
            var memberRawRev = member.Id == document.Id
                ? rawRev
                : member.RevisionLabel ?? (member.Metadata.TryGetValue("revision", out var mRev) ? mRev : null);

            var memberParsed = comparator.Parse(memberRawRev);
            if (!memberParsed.IsRecognized)
                continue;

            if (winner is null)
            {
                winner = member;
                continue;
            }

            var winnerRev = winner.Id == document.Id
                ? rawRev
                : winner.RevisionLabel ?? (winner.Metadata.TryGetValue("revision", out var wRev) ? wRev : null);

            var cmp = comparator.Compare(memberRawRev, winnerRev);
            if (cmp > 0 || (cmp == 0 && member.CreatedAtUtc > winner.CreatedAtUtc))
                winner = member;
        }

        group.AssignCurrent(winner?.Id);

        var supersededIds = new List<Guid>();
        foreach (var member in members)
        {
            var memberRawRev = member.Id == document.Id
                ? rawRev
                : member.RevisionLabel ?? (member.Metadata.TryGetValue("revision", out var mRev) ? mRev : null);
            var isCurrent = winner is not null && member.Id == winner.Id;

            member.SetRevisionStatus(group.Id, memberRawRev, isCurrent);
            if (!isCurrent)
                supersededIds.Add(member.Id);
        }

        if (supersededIds.Count > 0)
        {
            await projectionWriter.UpdateRevisionStatusAsync(
                supersededIds,
                isCurrentRevision: false,
                documentType: null,
                cancellationToken);
        }

        if (winner is not null)
        {
            await projectionWriter.UpdateRevisionStatusAsync(
                [winner.Id],
                isCurrentRevision: true,
                winner.DocumentType,
                cancellationToken);
        }

        return false;
    }
}

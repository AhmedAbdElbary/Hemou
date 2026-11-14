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

        RevisionGroup? oldGroup = null;
        if (document.RevisionGroupId.HasValue)
        {
            var existingGroup = await revisionGroupRepository.GetAsync(document.RevisionGroupId.Value, cancellationToken);
            if (existingGroup is not null && !string.Equals(existingGroup.IdentityKey.Value, identityKey, StringComparison.OrdinalIgnoreCase))
                oldGroup = existingGroup;
        }

        // Acquire advisory locks in deterministic sorted order to prevent deadlocks when moving between groups (H4)
        if (oldGroup is not null)
        {
            var keys = new[] { oldGroup.IdentityKey.Value, identityKey }
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray();
            await revisionGroupRepository.AcquireIdentityLockAsync(keys[0], cancellationToken);
            await revisionGroupRepository.AcquireIdentityLockAsync(keys[1], cancellationToken);
            await RecomputeOldGroupAsync(oldGroup, document.Id, opts.Schemes, cancellationToken);
        }
        else
        {
            await revisionGroupRepository.AcquireIdentityLockAsync(identityKey, cancellationToken);
        }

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

        // Determine highest-ranked recognized revision among all group members (unrecognized is excluded)
        Document? winner = null;
        foreach (var member in members)
        {
            var memberRawRev = ResolveMemberRevisionLabel(member, document.Id, rawRev);
            var memberParsed = comparator.Parse(memberRawRev);
            if (!memberParsed.IsRecognized)
                continue;

            if (winner is null)
            {
                winner = member;
                continue;
            }

            var winnerRev = ResolveMemberRevisionLabel(winner, document.Id, rawRev);
            var cmp = comparator.Compare(memberRawRev, winnerRev);
            if (cmp > 0 || (cmp == 0 && member.CreatedAtUtc > winner.CreatedAtUtc))
                winner = member;
        }

        group.AssignCurrent(winner?.Id);

        var supersededIds = new List<Guid>();
        foreach (var member in members)
        {
            var memberRawRev = ResolveMemberRevisionLabel(member, document.Id, rawRev);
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

        if (!parsedRev.IsRecognized)
        {
            const string reason = "Unrecognized revision label.";
            if (!await reviewItemRepository.ExistsPendingAsync(document.Id, "revision", reason, cancellationToken))
                reviewItemRepository.Add(ReviewItem.CreatePending(Guid.NewGuid(), document.Id, "revision", reason));

            return true;
        }

        return false;
    }

    private async Task RecomputeOldGroupAsync(
        RevisionGroup oldGroup,
        Guid movedDocumentId,
        string[][] schemes,
        CancellationToken cancellationToken)
    {
        var comparator = new RevisionComparator(schemes);
        var remaining = (await documentRepository.ListByRevisionGroupAsync(oldGroup.Id, cancellationToken))
            .Where(m => m.Id != movedDocumentId)
            .ToList();

        Document? oldWinner = null;
        foreach (var member in remaining)
        {
            var memberRev = ResolveMemberRevisionLabel(member, Guid.Empty, null);
            if (!comparator.Parse(memberRev).IsRecognized)
                continue;

            if (oldWinner is null)
            {
                oldWinner = member;
                continue;
            }

            var winnerRev = ResolveMemberRevisionLabel(oldWinner, Guid.Empty, null);
            var cmp = comparator.Compare(memberRev, winnerRev);
            if (cmp > 0 || (cmp == 0 && member.CreatedAtUtc > oldWinner.CreatedAtUtc))
                oldWinner = member;
        }

        oldGroup.AssignCurrent(oldWinner?.Id);

        var oldSuperseded = new List<Guid>();
        foreach (var member in remaining)
        {
            var memberRev = ResolveMemberRevisionLabel(member, Guid.Empty, null);
            var isCurrent = oldWinner is not null && member.Id == oldWinner.Id;
            member.SetRevisionStatus(oldGroup.Id, memberRev, isCurrent);
            if (!isCurrent)
                oldSuperseded.Add(member.Id);
        }

        if (oldSuperseded.Count > 0)
        {
            await projectionWriter.UpdateRevisionStatusAsync(
                oldSuperseded,
                isCurrentRevision: false,
                documentType: null,
                cancellationToken);
        }

        if (oldWinner is not null)
        {
            await projectionWriter.UpdateRevisionStatusAsync(
                [oldWinner.Id],
                isCurrentRevision: true,
                oldWinner.DocumentType,
                cancellationToken);
        }
    }

    private static string? ResolveMemberRevisionLabel(Document member, Guid currentDocId, string? currentRawRev) =>
        member.Id == currentDocId
            ? currentRawRev
            : member.RevisionLabel ?? (member.Metadata.TryGetValue("revision", out var mRev) ? mRev : null);
}

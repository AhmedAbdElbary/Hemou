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
    public string? ComputeIdentityKey(string documentType, IReadOnlyDictionary<string, string> metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (string.IsNullOrWhiteSpace(documentType))
            return null;

        if (!options.Value.IdentityKeyRules.TryGetValue(documentType.Trim(), out var idFieldName))
            return null;

        return metadata.TryGetValue(idFieldName, out var rawIdentifier)
            ? ComputeIdentityKey(documentType, rawIdentifier)
            : null;
    }

    public string? ComputeIdentityKey(string documentType, string? identifier)
    {
        if (string.IsNullOrWhiteSpace(documentType) || string.IsNullOrWhiteSpace(identifier))
            return null;

        if (!options.Value.IdentityKeyRules.ContainsKey(documentType.Trim()))
            return null;

        return $"{documentType.Trim().ToUpperInvariant()}:{identifier.Trim().ToUpperInvariant()}";
    }

    public async Task AcquireRevisionLocksAsync(
        Document document,
        string? candidateIdentityKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        var keys = new List<string>(2);
        if (document.RevisionGroupId.HasValue)
        {
            var existingKey = await revisionGroupRepository.GetIdentityKeyByIdAsync(document.RevisionGroupId.Value, cancellationToken);
            if (!string.IsNullOrWhiteSpace(existingKey))
                keys.Add(existingKey);
        }

        if (!string.IsNullOrWhiteSpace(candidateIdentityKey))
            keys.Add(candidateIdentityKey.Trim());

        foreach (var key in keys.Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
            await revisionGroupRepository.AcquireIdentityLockAsync(key, cancellationToken);
    }

    public async Task<bool> GroupAndSyncRevisionAsync(
        Document document,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        var opts = options.Value;
        var identityKey = ComputeIdentityKey(document.DocumentType, document.Metadata);
        if (identityKey is null)
            return false;

        RevisionGroup? oldGroup = null;
        if (document.RevisionGroupId.HasValue)
        {
            var existingGroup = await revisionGroupRepository.GetAsync(document.RevisionGroupId.Value, cancellationToken);
            if (existingGroup is not null && !string.Equals(existingGroup.IdentityKey.Value, identityKey, StringComparison.OrdinalIgnoreCase))
                oldGroup = existingGroup;
        }

        // Acquire advisory locks in deterministic sorted order (re-entrant if already held via AcquireRevisionLocksAsync)
        await AcquireRevisionLocksAsync(document, identityKey, cancellationToken);

        if (oldGroup is not null)
            await RecomputeGroupAsync(oldGroup, document.Id, opts.Schemes, cancellationToken);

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

    public async Task RecomputeGroupAfterDeletionAsync(
        Guid revisionGroupId,
        Guid deletedDocumentId,
        CancellationToken cancellationToken = default)
    {
        var group = await revisionGroupRepository.GetAsync(revisionGroupId, cancellationToken);
        if (group is null)
            return;

        await RecomputeGroupAsync(group, deletedDocumentId, options.Value.Schemes, cancellationToken);
    }

    private async Task RecomputeGroupAsync(
        RevisionGroup group,
        Guid? excludedDocumentId,
        string[][] schemes,
        CancellationToken cancellationToken)
    {
        var comparator = new RevisionComparator(schemes);
        var remaining = (await documentRepository.ListByRevisionGroupAsync(group.Id, cancellationToken))
            .Where(m => m.Id != excludedDocumentId)
            .ToList();

        Document? winner = null;
        foreach (var member in remaining)
        {
            var memberRev = ResolveMemberRevisionLabel(member, Guid.Empty, null);
            if (!comparator.Parse(memberRev).IsRecognized)
                continue;

            if (winner is null)
            {
                winner = member;
                continue;
            }

            var winnerRev = ResolveMemberRevisionLabel(winner, Guid.Empty, null);
            var cmp = comparator.Compare(memberRev, winnerRev);
            if (cmp > 0 || (cmp == 0 && member.CreatedAtUtc > winner.CreatedAtUtc))
                winner = member;
        }

        group.AssignCurrent(winner?.Id);

        var supersededIds = new List<Guid>();
        foreach (var member in remaining)
        {
            var memberRev = ResolveMemberRevisionLabel(member, Guid.Empty, null);
            var isCurrent = winner is not null && member.Id == winner.Id;
            member.SetRevisionStatus(group.Id, memberRev, isCurrent);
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
    }

    private static string? ResolveMemberRevisionLabel(Document member, Guid currentDocId, string? currentRawRev) =>
        member.Id == currentDocId
            ? currentRawRev
            : member.RevisionLabel ?? (member.Metadata.TryGetValue("revision", out var mRev) ? mRev : null);
}

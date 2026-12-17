using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Knowledge.Formats;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Application.Knowledge.Revisions;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Review;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Knowledge.Review;

public sealed class SubmitReviewDecisionHandler(
    IReviewItemRepository reviewItemRepository,
    IDocumentRepository documentRepository,
    IBlobStore blobStore,
    IContentSniffer contentSniffer,
    IFormatRegistry formatRegistry,
    IDocumentParserResolver parserResolver,
    IRevisionGroupingService revisionGroupingService,
    IIndexProfileProvider indexProfileProvider,
    DocumentChunkIndexingService chunkIndexingService,
    IRetrievalProjectionWriter projectionWriter,
    IIntegrationEventOutbox? outbox = null)
    : ICommandHandler<SubmitReviewDecisionCommand, Result<ReviewItemDto>>
{
    public async ValueTask<Result<ReviewItemDto>> Handle(
        SubmitReviewDecisionCommand command,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(command.Decision))
            return Result.Failure<ReviewItemDto>(new DomainError("ReviewItem.InvalidDecision", "A valid review decision is required."));

        if (command.CallerPrincipals.Count == 0)
            return Result.Failure<ReviewItemDto>(new DomainError("ReviewItem.NotFound", "Review item was not found."));

        var item = await reviewItemRepository.GetAsync(command.ReviewItemId, cancellationToken);
        if (item is null)
            return Result.Failure<ReviewItemDto>(new DomainError("ReviewItem.NotFound", "Review item was not found."));

        var doc = await documentRepository.GetAsync(item.DocumentId, cancellationToken);
        if (doc is null || doc.Status == DocumentStatus.Deleted)
            return Result.Failure<ReviewItemDto>(new DomainError("ReviewItem.NotFound", "Review item was not found."));

        var callerSet = command.CallerPrincipals
            .Select(Principal.Parse)
            .ToHashSet();

        if (!doc.Acl.AllowedPrincipals.Any(callerSet.Contains))
            return Result.Failure<ReviewItemDto>(new DomainError("ReviewItem.NotFound", "Review item was not found."));

        if (item.Status != ReviewStatus.Pending)
            return Result.Failure<ReviewItemDto>(new DomainError("ReviewItem.AlreadyResolved", $"Review item '{item.Id}' is already resolved."));

        // Validate field name and forbidden ACL keys BEFORE mutating ReviewItem or Document (H2)
        string? targetField = null;
        if (command.Decision == ReviewDecision.Correct)
        {
            targetField = !string.IsNullOrWhiteSpace(command.FieldName)
                ? command.FieldName.Trim()
                : item.FieldName;

            if (string.IsNullOrWhiteSpace(targetField))
                return Result.Failure<ReviewItemDto>(new DomainError("ReviewItem.FieldRequired", "FieldName is required when applying a correction."));

            if (Document.ForbiddenMetadataKeys.Contains(targetField))
                return Result.Failure<ReviewItemDto>(new DomainError("ReviewItem.ForbiddenField", $"FieldName '{targetField}' is forbidden because metadata cannot mutate ACL."));
        }

        // Acquire revision advisory locks FIRST, reload fresh DB state, then mutate & write rows (A1)
        var candidateIdentityKey = command.Decision == ReviewDecision.Correct && IsIdentityField(targetField!)
            ? revisionGroupingService.ComputeIdentityKey(doc.DocumentType, command.CorrectedValue)
            : revisionGroupingService.ComputeIdentityKey(doc.DocumentType, doc.Metadata);
        await revisionGroupingService.AcquireRevisionLocksAsync(doc, candidateIdentityKey, cancellationToken);
        doc = await documentRepository.ReloadFreshAsync(doc, cancellationToken);
        item = await reviewItemRepository.GetAsync(command.ReviewItemId, cancellationToken)
            ?? throw new InvalidOperationException($"ReviewItem '{command.ReviewItemId}' no longer exists.");

        if (item.Status != ReviewStatus.Pending)
            return Result.Failure<ReviewItemDto>(new DomainError("ReviewItem.AlreadyResolved", $"Review item '{item.Id}' is already resolved."));

        item.Resolve(command.Decision, command.Reviewer, command.CorrectedValue, command.DecisionNote);

        if (command.Decision == ReviewDecision.Correct)
        {
            doc.ApplyHumanFieldCorrection(targetField!, command.CorrectedValue!, command.CorrectedValue!.Trim(), command.Reviewer);

            if (IsRevisionAffectingField(targetField!))
                await revisionGroupingService.GroupAndSyncRevisionAsync(doc, cancellationToken);
        }

        // Unconditionally rebuild this single document's chunks and embeddings atomically in the same UoW (Decision X1, H3)
        var profileName = string.IsNullOrWhiteSpace(doc.IndexProfile) ? "docs" : doc.IndexProfile;
        var profile = indexProfileProvider.Get(profileName);

        Domain.Knowledge.Formats.SniffResult sniff;
        await using (var sniffStream = await blobStore.OpenReadAsync(doc.BlobHash, cancellationToken))
        {
            sniff = await contentSniffer.SniffAsync(sniffStream, doc.FileName, cancellationToken);
        }

        var decision = formatRegistry.Resolve(sniff.DeclaredExtension, sniff.DetectedMimeType, doc.Size.Value);
        if (!decision.IsSupported || decision.Definition is null)
            throw new InvalidOperationException($"Cannot rebuild document '{doc.Id}': format is unsupported.");

        var parser = parserResolver.Resolve(decision.Definition)
            ?? throw new InvalidOperationException($"Cannot rebuild document '{doc.Id}': no parser registered for '{decision.Definition.Name}'.");

        ParseOutcome parseOutcome;
        await using (var parseStream = await blobStore.OpenReadAsync(doc.BlobHash, cancellationToken))
        {
            parseOutcome = await parser.ParseAsync(parseStream, new ParseRequest(doc.FileName, decision.Definition), cancellationToken);
        }

        if (parseOutcome.Status != ParseStatus.Parsed || parseOutcome.Document is null)
            throw new InvalidOperationException($"Cannot rebuild document '{doc.Id}': parse status was '{parseOutcome.Status}'.");

        var aclStrings = doc.Acl.AllowedPrincipals.Select(p => p.ToString()).ToArray();
        var (ok, _, _) = await chunkIndexingService.ChunkEmbedAndProjectAsync(
            doc,
            parseOutcome.Document,
            profile,
            aclStrings,
            cancellationToken);

        if (!ok)
            throw new InvalidOperationException($"Failed to re-embed document '{doc.Id}' during review decision.");

        await projectionWriter.UpsertDocumentMetadataAsync(
            new DocumentMetadataProjectionInput(
                doc.Id,
                doc.Source,
                doc.Title,
                doc.DocumentType,
                doc.RevisionLabel,
                doc.IsCurrentRevision,
                aclStrings,
                doc.Metadata),
            cancellationToken);

        if (command.Decision is ReviewDecision.Accept or ReviewDecision.Correct &&
            doc.Status == DocumentStatus.NeedsReview &&
            !await reviewItemRepository.HasOtherPendingAsync(doc.Id, item.Id, cancellationToken))
        {
            doc.MarkIndexed(profile.EmbeddingModel, profile.Name);
        }

        outbox?.Enqueue(new MetadataCorrectionAppliedV1(
            Guid.NewGuid(),
            item.ResolvedAtUtc ?? DateTimeOffset.UtcNow,
            Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
            command.Reviewer,
            item.Id,
            doc.Id,
            command.Decision.ToString(),
            targetField ?? item.FieldName,
            command.CorrectedValue is null
                ? null
                : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(command.CorrectedValue)))));

        return Result.Success(new ReviewItemDto(
            item.Id,
            item.DocumentId,
            doc.Title,
            doc.FileName,
            doc.DocumentType,
            item.FieldName,
            item.Reason,
            item.Status.ToString(),
            item.Reviewer,
            item.Decision?.ToString(),
            item.DecisionNote,
            item.CorrectedValue,
            item.CreatedAtUtc,
            item.ResolvedAtUtc));
    }

    private static bool IsIdentityField(string fieldName) =>
        string.Equals(fieldName, "drawing_number", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(fieldName, "spec_number", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(fieldName, "certificate_number", StringComparison.OrdinalIgnoreCase);

    private static bool IsRevisionAffectingField(string fieldName) =>
        string.Equals(fieldName, "revision", StringComparison.OrdinalIgnoreCase) ||
        IsIdentityField(fieldName);
}

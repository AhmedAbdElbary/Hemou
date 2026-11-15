using Hemou.Application.Knowledge.Extraction;
using Hemou.Application.Knowledge.Formats;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Application.Knowledge.Revisions;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Review;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Knowledge;

public sealed class IngestDocumentService(
    IBlobStore blobStore,
    IStoredBlobRepository storedBlobRepository,
    IDocumentRepository documentRepository,
    IContentSniffer contentSniffer,
    IFormatRegistry formatRegistry,
    IDocumentParserResolver parserResolver,
    IDocumentClassifier classifier,
    IMetadataExtractor metadataExtractor,
    IReviewItemRepository reviewItemRepository,
    IRevisionGroupingService revisionGroupingService,
    DocumentChunkIndexingService chunkIndexingService,
    IIndexProfileProvider indexProfileProvider,
    IRetrievalProjectionWriter projectionWriter,
    IPublisher publisher)
{
    public async Task<FileIngestionResult> IngestFileAsync(
        IngestFileItem item,
        IngestionSourceDescriptor source,
        CancellationToken cancellationToken = default)
    {
        BlobDescriptor blobDesc;
        await using (var putStream = item.OpenStream())
        {
            blobDesc = await blobStore.PutAsync(putStream, cancellationToken);
        }

        var contentHash = ContentHash.Parse(blobDesc.Hash.Value);
        var aclPrincipals = source.AllowedPrincipals.Select(Principal.Parse).ToArray();
        var acl = AccessControlList.Create(aclPrincipals);
        var aclStrings = acl.AllowedPrincipals.Select(p => p.ToString()).ToArray();
        var profile = indexProfileProvider.Get(source.IndexProfile);

        var existing = await documentRepository.GetBySourceAndExternalIdAsync(
            source.Name,
            item.ExternalId,
            cancellationToken);

        if (existing is not null &&
            existing.Status != DocumentStatus.Deleted &&
            existing.ContentHash == contentHash &&
            string.Equals(existing.IndexProfile, profile.Name, StringComparison.Ordinal) &&
            string.Equals(existing.EmbeddingModel, profile.EmbeddingModel, StringComparison.Ordinal) &&
            !existing.IsOutdated &&
            IsParserCurrent(existing) &&
            IsClassifierCurrent(existing) &&
            IsExtractorCurrent(existing))
        {
            if (existing.UpdateAcl(acl))
            {
                if (existing.RevisionGroupId.HasValue)
                    await revisionGroupingService.AcquireRevisionLocksAsync(existing, null, cancellationToken);

                await projectionWriter.UpdateDocumentAclAsync(existing.Id, aclStrings, cancellationToken);
                return new FileIngestionResult(FileIngestionOutcome.Processed, 0);
            }

            return new FileIngestionResult(FileIngestionOutcome.Skipped, 0);
        }

        Domain.Knowledge.Formats.SniffResult sniff;
        await using (var sniffStream = item.OpenStream())
        {
            sniff = await contentSniffer.SniffAsync(sniffStream, item.FileName, cancellationToken);
        }

        var decision = formatRegistry.Resolve(sniff.DeclaredExtension, sniff.DetectedMimeType, blobDesc.Size.Value);
        var detectedMime = MimeType.Parse(sniff.DetectedMimeType);
        var defaultTitle = Path.GetFileNameWithoutExtension(item.FileName);
        if (string.IsNullOrWhiteSpace(defaultTitle))
            defaultTitle = item.FileName;

        await EnsureBlobReferenceAsync(blobDesc, detectedMime, existing?.BlobHash, existing is null, cancellationToken);

        var warnings = sniff.Warning is not null ? new[] { sniff.Warning } : Array.Empty<string>();
        Document doc;
        if (existing is null)
        {
            doc = Document.StoreAtL0(
                Guid.NewGuid(),
                source.Name,
                item.ExternalId,
                defaultTitle,
                item.FileName,
                sniff.DeclaredExtension,
                sniff.DetectedMimeType,
                detectedMime,
                blobDesc.Size,
                blobDesc.Hash,
                contentHash,
                acl,
                warnings);
            documentRepository.Add(doc);
        }
        else
        {
            doc = existing;
            doc.ReplaceContent(
                blobDesc.Hash,
                contentHash,
                blobDesc.Size,
                detectedMime,
                item.FileName,
                sniff.DeclaredExtension,
                sniff.DetectedMimeType,
                defaultTitle,
                warnings);
            doc.UpdateAcl(acl);
        }

        return await ProcessContentAsync(
            doc,
            () => Task.FromResult(item.OpenStream()),
            decision,
            profile,
            aclStrings,
            warnings,
            cancellationToken);
    }

    public async Task<FileIngestionResult> ReprocessFromBlobAsync(
        Document doc,
        IngestionSourceDescriptor source,
        CancellationToken cancellationToken = default)
    {
        var aclPrincipals = source.AllowedPrincipals.Select(Principal.Parse).ToArray();
        var acl = AccessControlList.Create(aclPrincipals);
        var aclStrings = acl.AllowedPrincipals.Select(p => p.ToString()).ToArray();

        var profile = indexProfileProvider.Get(source.IndexProfile);

        Domain.Knowledge.Formats.SniffResult sniff;
        await using (var sniffStream = await blobStore.OpenReadAsync(doc.BlobHash, cancellationToken))
        {
            sniff = await contentSniffer.SniffAsync(sniffStream, doc.FileName, cancellationToken);
        }

        var decision = formatRegistry.Resolve(sniff.DeclaredExtension, sniff.DetectedMimeType, doc.Size.Value);
        var warnings = sniff.Warning is not null ? new[] { sniff.Warning } : Array.Empty<string>();

        return await ProcessContentAsync(
            doc,
            () => blobStore.OpenReadAsync(doc.BlobHash, cancellationToken),
            decision,
            profile,
            aclStrings,
            warnings,
            cancellationToken,
            pendingAcl: acl);
    }

    public async Task DeleteMissingDocumentAsync(
        Document doc,
        CancellationToken cancellationToken = default)
    {
        var groupId = doc.RevisionGroupId;
        if (groupId.HasValue)
            await revisionGroupingService.AcquireRevisionLocksAsync(doc, null, cancellationToken);

        doc.MarkDeleted();
        documentRepository.Remove(doc);
        await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);

        if (groupId.HasValue)
            await revisionGroupingService.RecomputeGroupAfterDeletionAsync(groupId.Value, doc.Id, cancellationToken);

        var blob = await storedBlobRepository.GetAsync(doc.BlobHash, cancellationToken);
        blob?.RemoveReference();
    }

    public async Task PublishPostCommitNotificationsAsync(
        Guid documentId,
        int chunkCount,
        string indexProfile,
        bool removed,
        CancellationToken cancellationToken = default)
    {
        if (removed)
            await publisher.Publish(new DocumentRemovedFromIndex(documentId, DateTimeOffset.UtcNow), cancellationToken);
        else
            await publisher.Publish(new DocumentIndexingCompleted(documentId, chunkCount, indexProfile, DateTimeOffset.UtcNow), cancellationToken);
    }

    private async Task<FileIngestionResult> ProcessContentAsync(
        Document doc,
        Func<Task<Stream>> openStreamAsync,
        FormatDecision decision,
        IndexProfileDescriptor profile,
        IReadOnlyCollection<string> aclStrings,
        string[] initialWarnings,
        CancellationToken cancellationToken,
        AccessControlList? pendingAcl = null)
    {
        if (!decision.IsSupported || decision.Definition is null)
        {
            if (doc.RevisionGroupId.HasValue)
                await revisionGroupingService.AcquireRevisionLocksAsync(doc, null, cancellationToken);

            doc.MarkUnsupported(initialWarnings.FirstOrDefault());
            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            return new FileIngestionResult(FileIngestionOutcome.Processed, 0);
        }

        var parser = parserResolver.Resolve(decision.Definition);
        if (parser is null)
        {
            if (doc.RevisionGroupId.HasValue)
                await revisionGroupingService.AcquireRevisionLocksAsync(doc, null, cancellationToken);

            doc.MarkUnsupported($"No parser registered for format '{decision.Definition.Name}'.");
            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            return new FileIngestionResult(FileIngestionOutcome.Processed, 0);
        }

        ParseOutcome parseOutcome;
        await using (var parseStream = await openStreamAsync())
        {
            parseOutcome = await parser.ParseAsync(
                parseStream,
                new ParseRequest(doc.FileName, decision.Definition),
                cancellationToken);
        }

        if (parseOutcome.Status == ParseStatus.NeedsOcr)
        {
            if (doc.RevisionGroupId.HasValue)
                await revisionGroupingService.AcquireRevisionLocksAsync(doc, null, cancellationToken);

            var ocrWarnings = initialWarnings.Concat(parseOutcome.Document?.Warnings ?? []).ToArray();
            doc.MarkNeedsOcr(ocrWarnings);
            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            return new FileIngestionResult(FileIngestionOutcome.Processed, 0);
        }

        if (parseOutcome.Status == ParseStatus.Failed || parseOutcome.Document is null)
        {
            if (doc.RevisionGroupId.HasValue)
                await revisionGroupingService.AcquireRevisionLocksAsync(doc, null, cancellationToken);

            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            doc.MarkFailed(parseOutcome.ErrorMessage ?? "Document parsing failed.");
            return new FileIngestionResult(FileIngestionOutcome.Failed, 0);
        }

        // Parse, classify, extract, and embed IN MEMORY before acquiring advisory locks or writing DB rows (A1)
        var parsedDoc = parseOutcome.Document;
        var classification = await classifier.ClassifyAsync(parsedDoc, doc.FileName, cancellationToken);
        var docType = classification.DocumentType;
        var title = parsedDoc.Attributes.TryGetValue("title", out var parsedTitle) && !string.IsNullOrWhiteSpace(parsedTitle)
            ? parsedTitle
            : doc.Title;
        var combinedWarnings = initialWarnings.Concat(parsedDoc.Warnings).ToArray();

        var extraction = await metadataExtractor.ExtractAsync(parsedDoc, docType, doc.FileName, cancellationToken);
        var effectiveMeta = BuildEffectiveMetadata(doc, extraction.Fields);
        var candidateIdentityKey = revisionGroupingService.ComputeIdentityKey(docType, effectiveMeta);

        var (succeeded, embeddingCallCount, projectionInputs) = await chunkIndexingService.PrepareChunkProjectionsAsync(
            doc.Id,
            docType,
            doc.IsCurrentRevision,
            title,
            effectiveMeta,
            parsedDoc,
            profile,
            cancellationToken);

        // Lock hierarchy: advisory locks FIRST, reload fresh DB state, then mutate & write rows (A1)
        await revisionGroupingService.AcquireRevisionLocksAsync(doc, candidateIdentityKey, cancellationToken);
        await documentRepository.ReloadIfPersistedAsync(doc, cancellationToken);

        if (pendingAcl is not null)
            doc.UpdateAcl(pendingAcl);

        doc.MarkParsed(parser.Name, parser.Version, title, docType, combinedWarnings);
        doc.ApplyClassification(classification);
        doc.ApplyExtractedFields(extraction.Fields, extraction.ExtractorVersion);

        var needsReview = classification.NeedsReview || extraction.NeedsReview;
        if (classification.NeedsReview)
        {
            const string clsReason = "Classification confidence below threshold.";
            if (!await reviewItemRepository.ExistsPendingAsync(doc.Id, null, clsReason, cancellationToken))
                reviewItemRepository.Add(ReviewItem.CreatePending(Guid.NewGuid(), doc.Id, null, clsReason));
        }

        foreach (var reason in extraction.ReviewReasons.Distinct(StringComparer.Ordinal))
        {
            if (!await reviewItemRepository.ExistsPendingAsync(doc.Id, null, reason, cancellationToken))
                reviewItemRepository.Add(ReviewItem.CreatePending(Guid.NewGuid(), doc.Id, null, reason));
        }

        if (!succeeded)
        {
            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            doc.MarkFailed("Embedding generation failed.");
            return new FileIngestionResult(FileIngestionOutcome.Failed, 0);
        }

        if (projectionInputs.Count == 0)
        {
            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            if (await revisionGroupingService.GroupAndSyncRevisionAsync(doc, cancellationToken))
                needsReview = true;

            if (needsReview)
                doc.MarkNeedsReview(profile.EmbeddingModel, profile.Name);
            else
                doc.MarkIndexed(profile.EmbeddingModel, profile.Name);
            return new FileIngestionResult(FileIngestionOutcome.Processed, 0);
        }

        await projectionWriter.ReplaceDocumentChunksAsync(
            doc.Id,
            projectionInputs,
            aclStrings,
            profile.Name,
            cancellationToken);

        if (await revisionGroupingService.GroupAndSyncRevisionAsync(doc, cancellationToken))
            needsReview = true;

        if (needsReview)
            doc.MarkNeedsReview(profile.EmbeddingModel, profile.Name);
        else
            doc.MarkIndexed(profile.EmbeddingModel, profile.Name);

        return new FileIngestionResult(
            FileIngestionOutcome.Processed,
            embeddingCallCount,
            doc.Id,
            projectionInputs.Count,
            profile.Name);
    }

    private bool IsParserCurrent(Document existing)
    {
        var decision = formatRegistry.Resolve(existing.Extension, existing.DetectedMimeType.Value, existing.Size.Value);
        if (!decision.IsSupported || decision.Definition is null)
            return existing.Status == DocumentStatus.Unsupported;

        var parser = parserResolver.Resolve(decision.Definition);
        return parser is not null &&
               string.Equals(existing.ParserName, parser.Name, StringComparison.Ordinal) &&
               string.Equals(existing.ParserVersion, parser.Version, StringComparison.Ordinal);
    }

    private bool IsExtractorCurrent(Document existing) =>
        existing.Status is DocumentStatus.Unsupported or DocumentStatus.NeedsOcr ||
        string.Equals(existing.ExtractorVersion, metadataExtractor.ExtractorVersion, StringComparison.Ordinal);

    private bool IsClassifierCurrent(Document existing) =>
        existing.Status is DocumentStatus.Unsupported or DocumentStatus.NeedsOcr ||
        string.Equals(existing.ClassifierVersion, classifier.ClassifierVersion, StringComparison.Ordinal);

    private static Dictionary<string, string> BuildEffectiveMetadata(
        Document doc,
        IReadOnlyList<Domain.Knowledge.Extraction.ExtractedFieldInput> extracted)
    {
        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in extracted)
        {
            meta[field.FieldName.Trim()] = string.IsNullOrWhiteSpace(field.NormalizedValue)
                ? field.Value
                : field.NormalizedValue;
        }

        foreach (var existing in doc.ExtractedFields)
        {
            if (!existing.IsHumanCorrected)
                continue;

            meta[existing.FieldName] = string.IsNullOrWhiteSpace(existing.NormalizedValue)
                ? existing.Value
                : existing.NormalizedValue;
        }

        return meta;
    }

    private async Task EnsureBlobReferenceAsync(
        BlobDescriptor blobDesc,
        MimeType detectedMime,
        BlobHash? previousBlobHash,
        bool isNewDocument,
        CancellationToken cancellationToken)
    {
        var blob = await storedBlobRepository.GetAsync(blobDesc.Hash, cancellationToken);
        if (blob is null)
        {
            blob = StoredBlob.Create(blobDesc.Hash, blobDesc.Size, detectedMime, initialReferenceCount: 1);
            storedBlobRepository.Add(blob);
        }
        else if (isNewDocument || previousBlobHash != blobDesc.Hash)
        {
            blob.AddReference();
        }

        if (!isNewDocument && previousBlobHash is not null && previousBlobHash != blobDesc.Hash)
        {
            var oldBlob = await storedBlobRepository.GetAsync(previousBlobHash, cancellationToken);
            oldBlob?.RemoveReference();
        }
    }
}

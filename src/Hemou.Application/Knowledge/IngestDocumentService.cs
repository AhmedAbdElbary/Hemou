using Hemou.Application.Knowledge.Contracts;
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
    IPublisher publisher,
    IChildDocumentExtractor? childExtractor = null)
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

        using var aiScope = IngestionAiContext.BeginScope(source.Name, profile.Name, existing?.Id);

        if (existing is not null && existing.IsAclOverridden)
        {
            acl = existing.Acl;
            aclStrings = acl.AllowedPrincipals.Select(p => p.ToString()).ToArray();
        }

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
            var effectiveExistingAcl = await ComputeEffectiveAclAsync(existing, acl, cancellationToken);
            var effectiveExistingStrings = effectiveExistingAcl.AllowedPrincipals.Select(p => p.ToString()).ToArray();
            if (!existing.IsAclOverridden && existing.UpdateAcl(effectiveExistingAcl))
            {
                if (existing.RevisionGroupId.HasValue)
                    await revisionGroupingService.AcquireRevisionLocksAsync(existing, null, cancellationToken);

                await projectionWriter.UpdateDocumentAclAsync(existing.Id, effectiveExistingStrings, cancellationToken);
                await PropagateAclToDescendantsAsync(existing.Id, effectiveExistingAcl, cancellationToken);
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
        PendingDocumentUpdate? pendingUpdate = null;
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
            pendingUpdate = new PendingDocumentUpdate(
                blobDesc.Hash,
                contentHash,
                blobDesc.Size,
                detectedMime,
                item.FileName,
                sniff.DeclaredExtension,
                sniff.DetectedMimeType,
                defaultTitle,
                warnings);
        }

        return await ProcessContentAsync(
            doc,
            () => Task.FromResult(item.OpenStream()),
            decision,
            profile,
            acl,
            aclStrings,
            warnings,
            cancellationToken,
            pendingUpdate: pendingUpdate);
    }

    public async Task<FileIngestionResult> ReprocessFromBlobAsync(
        Document doc,
        IngestionSourceDescriptor source,
        CancellationToken cancellationToken = default)
    {
        var candidateAcl = doc.IsAclOverridden
            ? doc.Acl
            : AccessControlList.Create(source.AllowedPrincipals.Select(Principal.Parse).ToArray());
        var acl = await ComputeEffectiveAclAsync(doc, candidateAcl, cancellationToken);
        var aclStrings = acl.AllowedPrincipals.Select(p => p.ToString()).ToArray();

        var profile = indexProfileProvider.Get(source.IndexProfile);
        using var aiScope = IngestionAiContext.BeginScope(source.Name, profile.Name, doc.Id);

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
            acl,
            aclStrings,
            warnings,
            cancellationToken);
    }

    public async Task<FileIngestionResult> ProcessUploadedDocumentAsync(
        Document doc,
        string indexProfile = "docs",
        CancellationToken cancellationToken = default)
    {
        var acl = doc.Acl;
        var aclStrings = acl.AllowedPrincipals.Select(p => p.ToString()).ToArray();
        var profile = indexProfileProvider.Get(indexProfile);
        using var aiScope = IngestionAiContext.BeginScope(doc.Source, profile.Name, doc.Id);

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
            acl,
            aclStrings,
            warnings,
            cancellationToken);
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
        await projectionWriter.DeleteDocumentMetadataAsync(doc.Id, cancellationToken);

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
        AccessControlList pendingAcl,
        IReadOnlyCollection<string> aclStrings,
        string[] initialWarnings,
        CancellationToken cancellationToken,
        PendingDocumentUpdate? pendingUpdate = null,
        int depth = 0,
        ArchiveLineageBudget? lineageBudget = null)
    {
        var fileName = pendingUpdate?.FileName ?? doc.FileName;

        if (!decision.IsSupported || decision.Definition is null)
        {
            if (doc.RevisionGroupId.HasValue)
                await revisionGroupingService.AcquireRevisionLocksAsync(doc, null, cancellationToken);

            doc = await documentRepository.ReloadFreshAsync(doc, cancellationToken);
            ApplyPendingDocumentUpdates(doc, pendingUpdate, pendingAcl);
            doc.MarkUnsupported(initialWarnings.FirstOrDefault());
            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            await projectionWriter.DeleteDocumentMetadataAsync(doc.Id, cancellationToken);
            return new FileIngestionResult(FileIngestionOutcome.Processed, 0);
        }

        var parser = parserResolver.Resolve(decision.Definition);
        if (parser is null)
        {
            if (doc.RevisionGroupId.HasValue)
                await revisionGroupingService.AcquireRevisionLocksAsync(doc, null, cancellationToken);

            doc = await documentRepository.ReloadFreshAsync(doc, cancellationToken);
            ApplyPendingDocumentUpdates(doc, pendingUpdate, pendingAcl);
            doc.MarkUnsupported($"No parser registered for format '{decision.Definition.Name}'.");
            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            await projectionWriter.DeleteDocumentMetadataAsync(doc.Id, cancellationToken);
            return new FileIngestionResult(FileIngestionOutcome.Processed, 0);
        }

        lineageBudget ??= new ArchiveLineageBudget();
        ParseOutcome parseOutcome;
        IReadOnlyList<ExtractedChildDocument> extractedChildren = [];
        var supportsChildren = childExtractor is not null &&
            (string.Equals(decision.Definition.ParserName, "ZipArchive", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(decision.Definition.ParserName, "Email", StringComparison.OrdinalIgnoreCase));

        await using (var parseStream = await openStreamAsync())
        {
            if (supportsChildren)
            {
                var workerResp = await childExtractor!.ExtractAsync(
                    parseStream,
                    new ParseRequest(fileName, decision.Definition),
                    depth: depth,
                    cancellationToken,
                    lineageBudget);
                parseOutcome = workerResp.Outcome;
                extractedChildren = workerResp.Children;
            }
            else
            {
                parseOutcome = await parser.ParseAsync(
                    parseStream,
                    new ParseRequest(fileName, decision.Definition),
                    cancellationToken);
            }
        }

        if (parseOutcome.Status == ParseStatus.NeedsOcr)
        {
            if (doc.RevisionGroupId.HasValue)
                await revisionGroupingService.AcquireRevisionLocksAsync(doc, null, cancellationToken);

            doc = await documentRepository.ReloadFreshAsync(doc, cancellationToken);
            ApplyPendingDocumentUpdates(doc, pendingUpdate, pendingAcl);
            var ocrWarnings = initialWarnings.Concat(parseOutcome.Document?.Warnings ?? []).ToArray();
            doc.MarkNeedsOcr(ocrWarnings);
            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            await projectionWriter.DeleteDocumentMetadataAsync(doc.Id, cancellationToken);
            return new FileIngestionResult(FileIngestionOutcome.Processed, 0);
        }

        if (parseOutcome.Status == ParseStatus.Failed || parseOutcome.Document is null)
        {
            if (doc.RevisionGroupId.HasValue)
                await revisionGroupingService.AcquireRevisionLocksAsync(doc, null, cancellationToken);

            doc = await documentRepository.ReloadFreshAsync(doc, cancellationToken);
            ApplyPendingDocumentUpdates(doc, pendingUpdate, pendingAcl);
            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            await projectionWriter.DeleteDocumentMetadataAsync(doc.Id, cancellationToken);
            doc.MarkFailed(parseOutcome.ErrorMessage ?? "Document parsing failed.");
            return new FileIngestionResult(FileIngestionOutcome.Failed, 0);
        }

        // Parse, classify, extract, and embed IN MEMORY before acquiring advisory locks or writing DB rows (A1)
        var parsedDoc = parseOutcome.Document;
        var classification = await classifier.ClassifyAsync(parsedDoc, fileName, cancellationToken);
        var docType = classification.DocumentType;
        var title = parsedDoc.Attributes.TryGetValue("title", out var parsedTitle) && !string.IsNullOrWhiteSpace(parsedTitle)
            ? parsedTitle
            : (pendingUpdate?.Title ?? doc.Title);
        var combinedWarnings = initialWarnings.Concat(parsedDoc.Warnings).ToArray();

        var extraction = await metadataExtractor.ExtractAsync(parsedDoc, docType, fileName, cancellationToken);
        var humanSnapshot = SnapshotHumanCorrectedFields(doc);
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

        // Lock hierarchy: advisory locks FIRST, full fresh reload, reapply pending updates & check human-field drift (A1, R1, R2)
        await revisionGroupingService.AcquireRevisionLocksAsync(doc, candidateIdentityKey, cancellationToken);
        doc = await documentRepository.ReloadFreshAsync(doc, cancellationToken);
        AccessControlList effectiveAcl;
        (effectiveAcl, aclStrings) = await RefreshEffectiveAclAsync(doc, pendingAcl, cancellationToken);
        ApplyPendingDocumentUpdates(doc, pendingUpdate, effectiveAcl);

        doc.MarkParsed(parser.Name, parser.Version, title, docType, combinedWarnings);
        doc.ApplyClassification(classification);
        doc.ApplyExtractedFields(extraction.Fields, extraction.ExtractorVersion);

        if (HumanCorrectedFieldsChanged(humanSnapshot, doc))
        {
            var refreshedKey = revisionGroupingService.ComputeIdentityKey(doc.DocumentType, doc.Metadata);
            if (!string.Equals(refreshedKey, candidateIdentityKey, StringComparison.Ordinal))
                await revisionGroupingService.AcquireRevisionLocksAsync(doc, refreshedKey, cancellationToken);

            (succeeded, embeddingCallCount, projectionInputs) = await chunkIndexingService.PrepareChunkProjectionsAsync(
                doc.Id,
                doc.DocumentType,
                doc.IsCurrentRevision,
                doc.Title,
                doc.Metadata,
                parsedDoc,
                profile,
                cancellationToken);
        }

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
            await projectionWriter.DeleteDocumentMetadataAsync(doc.Id, cancellationToken);
            doc.MarkFailed("Embedding generation failed.");
            return new FileIngestionResult(FileIngestionOutcome.Failed, 0);
        }

        if (projectionInputs.Count == 0)
        {
            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            if (await revisionGroupingService.GroupAndSyncRevisionAsync(doc, cancellationToken))
                needsReview = true;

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

        if (needsReview)
            doc.MarkNeedsReview(profile.EmbeddingModel, profile.Name);
        else
            doc.MarkIndexed(profile.EmbeddingModel, profile.Name);

        var totalEmbeddingCalls = embeddingCallCount;
        if (extractedChildren.Count > 0)
        {
            totalEmbeddingCalls += await IngestExtractedChildrenAsync(
                doc,
                extractedChildren,
                profile,
                lineageBudget,
                cancellationToken);
        }
        else
        {
            await PropagateAclToDescendantsAsync(doc.Id, doc.Acl, cancellationToken);
        }

        return new FileIngestionResult(
            FileIngestionOutcome.Processed,
            totalEmbeddingCalls,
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

    private async Task<int> IngestExtractedChildrenAsync(
        Document parentDoc,
        IReadOnlyList<ExtractedChildDocument> children,
        IndexProfileDescriptor profile,
        ArchiveLineageBudget lineageBudget,
        CancellationToken cancellationToken)
    {
        var totalEmbeddingCalls = 0;
        var parentAcl = parentDoc.Acl;
        var parentAclStrings = parentAcl.AllowedPrincipals.Select(p => p.ToString()).ToArray();

        foreach (var child in children)
        {
            var bytes = Convert.FromBase64String(child.ContentBase64);
            BlobDescriptor childBlob;
            await using (var putStream = new MemoryStream(bytes, writable: false))
            {
                childBlob = await blobStore.PutAsync(putStream, cancellationToken);
            }

            Domain.Knowledge.Formats.SniffResult sniff;
            await using (var sniffStream = new MemoryStream(bytes, writable: false))
            {
                sniff = await contentSniffer.SniffAsync(sniffStream, child.FileName, cancellationToken);
            }

            var childContentHash = ContentHash.Parse(childBlob.Hash.Value);
            var detectedMime = MimeType.Parse(sniff.DetectedMimeType);
            var childExternalId = $"{parentDoc.ExternalId}!/{child.RelativePath}";

            var existingChild = await documentRepository.GetBySourceAndExternalIdAsync(
                parentDoc.Source,
                childExternalId,
                cancellationToken);

            await EnsureBlobReferenceAsync(childBlob, detectedMime, existingChild?.BlobHash, existingChild is null, cancellationToken);

            var childTitle = Path.GetFileNameWithoutExtension(child.FileName);
            if (string.IsNullOrWhiteSpace(childTitle))
                childTitle = child.FileName;

            var childWarnings = sniff.Warning is not null ? new[] { sniff.Warning } : Array.Empty<string>();
            Document childDoc;
            PendingDocumentUpdate? childPendingUpdate = null;
            if (existingChild is null)
            {
                childDoc = Document.StoreChildAtL0(
                    Guid.NewGuid(),
                    parentDoc.Id,
                    parentAcl,
                    parentDoc.Source,
                    childExternalId,
                    childTitle,
                    child.FileName,
                    sniff.DeclaredExtension,
                    sniff.DetectedMimeType,
                    detectedMime,
                    childBlob.Size,
                    childBlob.Hash,
                    childContentHash,
                    warnings: childWarnings);
                documentRepository.Add(childDoc);
            }
            else
            {
                childDoc = existingChild;
                childPendingUpdate = new PendingDocumentUpdate(
                    childBlob.Hash,
                    childContentHash,
                    childBlob.Size,
                    detectedMime,
                    child.FileName,
                    sniff.DeclaredExtension,
                    sniff.DetectedMimeType,
                    childTitle,
                    childWarnings);
            }

            var childDecision = formatRegistry.Resolve(sniff.DeclaredExtension, sniff.DetectedMimeType, childBlob.Size.Value);
            var childResult = await ProcessContentAsync(
                childDoc,
                () => Task.FromResult<Stream>(new MemoryStream(bytes, writable: false)),
                childDecision,
                profile,
                parentAcl,
                parentAclStrings,
                childWarnings,
                cancellationToken,
                pendingUpdate: childPendingUpdate,
                depth: child.Depth,
                lineageBudget: lineageBudget);

            totalEmbeddingCalls += childResult.EmbeddingCalls;
        }

        return totalEmbeddingCalls;
    }

    private async Task<AccessControlList> ComputeEffectiveAclAsync(
        Document doc,
        AccessControlList candidateAcl,
        CancellationToken cancellationToken,
        bool reloadAncestors = false)
    {
        if (!doc.ParentDocumentId.HasValue)
            return candidateAcl;

        var current = candidateAcl;
        var visited = new HashSet<Guid> { doc.Id };
        var parentId = doc.ParentDocumentId;

        while (parentId.HasValue && visited.Add(parentId.Value))
        {
            var parent = await documentRepository.GetAsync(parentId.Value, cancellationToken);
            if (parent is null)
                break;

            if (reloadAncestors)
                parent = await documentRepository.ReloadFreshAsync(parent, cancellationToken);

            var parentSet = parent.Acl.AllowedPrincipals.ToHashSet();
            var intersected = current.AllowedPrincipals.Where(parentSet.Contains).ToArray();
            current = intersected.Length > 0
                ? AccessControlList.Create(intersected)
                : AccessControlList.Create(parent.Acl.AllowedPrincipals);

            parentId = parent.ParentDocumentId;
        }

        return current;
    }

    private async Task<(AccessControlList EffectiveAcl, string[] AclStrings)> RefreshEffectiveAclAsync(
        Document reloadedDoc,
        AccessControlList pendingAcl,
        CancellationToken cancellationToken)
    {
        var candidateAcl = reloadedDoc.IsAclOverridden ? reloadedDoc.Acl : pendingAcl;
        var effectiveAcl = await ComputeEffectiveAclAsync(
            reloadedDoc,
            candidateAcl,
            cancellationToken,
            reloadAncestors: true);
        var aclStrings = effectiveAcl.AllowedPrincipals.Select(p => p.ToString()).ToArray();
        return (effectiveAcl, aclStrings);
    }

    private async Task PropagateAclToDescendantsAsync(
        Guid rootDocumentId,
        AccessControlList parentAcl,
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
                if (child.UpdateAcl(effectiveParentAcl))
                {
                    var childStrings = child.Acl.AllowedPrincipals.Select(p => p.ToString()).ToArray();
                    await projectionWriter.UpdateDocumentAclAsync(child.Id, childStrings, cancellationToken);
                }

                queue.Enqueue((child.Id, child.Acl));
            }
        }
    }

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

    private static void ApplyPendingDocumentUpdates(
        Document doc,
        PendingDocumentUpdate? pendingUpdate,
        AccessControlList pendingAcl)
    {
        if (pendingUpdate is not null)
        {
            doc.ReplaceContent(
                pendingUpdate.BlobHash,
                pendingUpdate.ContentHash,
                pendingUpdate.Size,
                pendingUpdate.DetectedMimeType,
                pendingUpdate.FileName,
                pendingUpdate.Extension,
                pendingUpdate.DeclaredMimeType,
                pendingUpdate.Title,
                pendingUpdate.Warnings);
        }

        doc.UpdateAcl(pendingAcl);
    }

    private static Dictionary<string, (string Value, int Version)> SnapshotHumanCorrectedFields(Document doc) =>
        doc.ExtractedFields
            .Where(f => f.IsHumanCorrected)
            .ToDictionary(
                f => f.FieldName,
                f => (f.Value, f.Version),
                StringComparer.OrdinalIgnoreCase);

    private static bool HumanCorrectedFieldsChanged(
        IReadOnlyDictionary<string, (string Value, int Version)> snapshot,
        Document refreshed)
    {
        var current = refreshed.ExtractedFields.Where(f => f.IsHumanCorrected).ToList();
        if (current.Count != snapshot.Count)
            return true;

        foreach (var field in current)
        {
            if (!snapshot.TryGetValue(field.FieldName, out var prev) ||
                prev.Version != field.Version ||
                !string.Equals(prev.Value, field.Value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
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

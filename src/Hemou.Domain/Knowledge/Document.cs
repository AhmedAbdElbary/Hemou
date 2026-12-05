using Hemou.Domain.Knowledge.Classification;
using Hemou.Domain.Knowledge.Extraction;
using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge;

public sealed class Document : AggregateRoot<Guid>
{
    public static readonly IReadOnlySet<string> ForbiddenMetadataKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "allowed_principals",
        "allowedprincipals",
        "acl",
        "principals"
    };

    private Dictionary<string, string> _metadata = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _warnings = [];
    private List<ExtractedField> _extractedFields = [];

    private Document() : base(Guid.Empty)
    {
        Source = string.Empty;
        ExternalId = string.Empty;
        Title = string.Empty;
        FileName = string.Empty;
        Extension = string.Empty;
        DeclaredMimeType = string.Empty;
        DetectedMimeType = default!;
        Size = default!;
        BlobHash = default!;
        ContentHash = default!;
        DocumentType = "Generic";
        Acl = default!;
    }

    private Document(
        Guid id,
        string source,
        string externalId,
        string title,
        string fileName,
        string extension,
        string declaredMimeType,
        MimeType detectedMimeType,
        ByteSize size,
        BlobHash blobHash,
        ContentHash contentHash,
        AccessControlList acl,
        DateTimeOffset nowUtc,
        Guid? parentDocumentId = null) : base(id)
    {
        Source = source;
        ExternalId = externalId;
        Title = title;
        FileName = fileName;
        Extension = extension;
        DeclaredMimeType = declaredMimeType;
        DetectedMimeType = detectedMimeType;
        Size = size;
        BlobHash = blobHash;
        ContentHash = contentHash;
        Level = ProcessingLevel.L0Stored;
        Status = DocumentStatus.Pending;
        DocumentType = "Generic";
        Acl = acl;
        ParentDocumentId = parentDocumentId;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
        Version = 1;
    }

    public string Source { get; private set; }
    public string ExternalId { get; private set; }
    public string Title { get; private set; }
    public string FileName { get; private set; }
    public string Extension { get; private set; }
    public string DeclaredMimeType { get; private set; }
    public MimeType DetectedMimeType { get; private set; }
    public ByteSize Size { get; private set; }
    public BlobHash BlobHash { get; private set; }
    public ContentHash ContentHash { get; private set; }
    public ProcessingLevel Level { get; private set; }
    public DocumentStatus Status { get; private set; }
    public string DocumentType { get; private set; }
    public IReadOnlyDictionary<string, string> Metadata => _metadata;
    public IReadOnlyList<string> Warnings => _warnings;
    public IReadOnlyList<ExtractedField> ExtractedFields => _extractedFields;
    public AccessControlList Acl { get; private set; }
    public bool IsAclOverridden { get; private set; }
    public string? AclOverriddenBy { get; private set; }
    public DateTimeOffset? AclOverriddenAtUtc { get; private set; }
    public string? ParserName { get; private set; }
    public string? ParserVersion { get; private set; }
    public double? ClassificationConfidence { get; private set; }
    public ClassificationMethod? ClassificationMethod { get; private set; }
    public string? ClassifierVersion { get; private set; }
    public string? ExtractorVersion { get; private set; }
    public Guid? RevisionGroupId { get; private set; }
    public string? RevisionLabel { get; private set; }
    public bool IsCurrentRevision { get; private set; } = true;
    public Guid? ParentDocumentId { get; private set; }
    public string? EmbeddingModel { get; private set; }
    public string? IndexProfile { get; private set; }
    public bool IsOutdated { get; private set; }
    public string? ErrorMessage { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public int Version { get; private set; }

    public static Document StoreAtL0(
        Guid id,
        string source,
        string externalId,
        string title,
        string fileName,
        string extension,
        string declaredMimeType,
        MimeType detectedMimeType,
        ByteSize size,
        BlobHash blobHash,
        ContentHash contentHash,
        AccessControlList acl,
        IReadOnlyList<string>? warnings = null,
        DateTimeOffset? nowUtc = null)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Document Id cannot be empty.", nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(detectedMimeType);
        ArgumentNullException.ThrowIfNull(size);
        ArgumentNullException.ThrowIfNull(blobHash);
        ArgumentNullException.ThrowIfNull(contentHash);
        ArgumentNullException.ThrowIfNull(acl);

        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        var doc = new Document(
            id,
            source.Trim(),
            externalId.Trim(),
            title.Trim(),
            fileName.Trim(),
            extension.Trim().ToLowerInvariant(),
            declaredMimeType.Trim().ToLowerInvariant(),
            detectedMimeType,
            size,
            blobHash,
            contentHash,
            acl,
            timestamp);

        if (warnings is { Count: > 0 })
            doc._warnings = warnings.ToList();

        doc.RaiseDomainEvent(new DocumentStoredAtL0(doc.Id, doc.Source, doc.ExternalId, doc.BlobHash, timestamp));
        return doc;
    }

    public static Document StoreChildAtL0(
        Guid id,
        Guid parentDocumentId,
        AccessControlList parentAcl,
        string source,
        string externalId,
        string title,
        string fileName,
        string extension,
        string declaredMimeType,
        MimeType detectedMimeType,
        ByteSize size,
        BlobHash blobHash,
        ContentHash contentHash,
        AccessControlList? requestedAcl = null,
        IReadOnlyList<string>? warnings = null,
        DateTimeOffset? nowUtc = null)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Document Id cannot be empty.", nameof(id));
        if (parentDocumentId == Guid.Empty)
            throw new ArgumentException("ParentDocumentId cannot be empty.", nameof(parentDocumentId));
        ArgumentNullException.ThrowIfNull(parentAcl);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(detectedMimeType);
        ArgumentNullException.ThrowIfNull(size);
        ArgumentNullException.ThrowIfNull(blobHash);
        ArgumentNullException.ThrowIfNull(contentHash);

        var effectiveAcl = requestedAcl is null
            ? AccessControlList.Create(parentAcl.AllowedPrincipals)
            : EnsureChildAclDoesNotWidenParent(requestedAcl, parentAcl);

        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        var doc = new Document(
            id,
            source.Trim(),
            externalId.Trim(),
            title.Trim(),
            fileName.Trim(),
            extension.Trim().ToLowerInvariant(),
            declaredMimeType.Trim().ToLowerInvariant(),
            detectedMimeType,
            size,
            blobHash,
            contentHash,
            effectiveAcl,
            timestamp,
            parentDocumentId);

        if (warnings is { Count: > 0 })
            doc._warnings = warnings.ToList();

        doc.RaiseDomainEvent(new DocumentStoredAtL0(doc.Id, doc.Source, doc.ExternalId, doc.BlobHash, timestamp));
        return doc;
    }

    public static AccessControlList EnsureChildAclDoesNotWidenParent(
        AccessControlList childAcl,
        AccessControlList parentAcl)
    {
        ArgumentNullException.ThrowIfNull(childAcl);
        ArgumentNullException.ThrowIfNull(parentAcl);

        var parentSet = parentAcl.AllowedPrincipals.ToHashSet();
        if (childAcl.AllowedPrincipals.Any(p => !parentSet.Contains(p)))
            throw new InvalidOperationException("Child document ACL cannot widen parent ACL.");

        return AccessControlList.Create(childAcl.AllowedPrincipals);
    }

    public void MarkUnsupported(string? warning = null, DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();

        Level = ProcessingLevel.L0Stored;
        Status = DocumentStatus.Unsupported;
        EmbeddingModel = null;
        IndexProfile = null;
        ErrorMessage = null;
        IsOutdated = false;
        if (!string.IsNullOrWhiteSpace(warning) && !_warnings.Contains(warning, StringComparer.Ordinal))
            _warnings.Add(warning);

        Touch(nowUtc);
    }

    public void MarkParsed(
        string parserName,
        string parserVersion,
        string? title = null,
        string? documentType = null,
        IReadOnlyList<string>? warnings = null,
        DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        ArgumentException.ThrowIfNullOrWhiteSpace(parserName);
        ArgumentException.ThrowIfNullOrWhiteSpace(parserVersion);

        Level = ProcessingLevel.L1Parsed;
        Status = DocumentStatus.Pending;
        ParserName = parserName.Trim();
        ParserVersion = parserVersion.Trim();
        IsOutdated = false;
        ErrorMessage = null;

        if (!string.IsNullOrWhiteSpace(title))
            Title = title.Trim();

        if (!string.IsNullOrWhiteSpace(documentType))
            DocumentType = documentType.Trim();

        if (warnings is not null)
            _warnings = warnings.ToList();

        var timestamp = Touch(nowUtc);
        RaiseDomainEvent(new DocumentParsed(Id, ParserName, ParserVersion, timestamp));
    }

    public void MarkIndexed(string embeddingModel, string indexProfile, DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        if (Status == DocumentStatus.Unsupported)
            throw new InvalidOperationException("Cannot transition an Unsupported document directly to Indexed.");
        if (Level < ProcessingLevel.L1Parsed)
            throw new InvalidOperationException("Document must be parsed (L1Parsed) before it can be marked Indexed.");

        ArgumentException.ThrowIfNullOrWhiteSpace(embeddingModel);
        ArgumentException.ThrowIfNullOrWhiteSpace(indexProfile);

        Level = ProcessingLevel.L2Indexed;
        Status = DocumentStatus.Indexed;
        EmbeddingModel = embeddingModel.Trim();
        IndexProfile = indexProfile.Trim();
        ErrorMessage = null;
        IsOutdated = false;
        Touch(nowUtc);
    }

    public void ApplyClassification(ClassificationResult classification, DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        ArgumentNullException.ThrowIfNull(classification);
        ArgumentException.ThrowIfNullOrWhiteSpace(classification.DocumentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(classification.ClassifierVersion);

        DocumentType = classification.DocumentType.Trim();
        ClassificationConfidence = Math.Clamp(classification.Confidence, 0.0, 1.0);
        ClassificationMethod = classification.Method;
        ClassifierVersion = classification.ClassifierVersion.Trim();
        Touch(nowUtc);
    }

    public void MarkNeedsReview(string embeddingModel, string indexProfile, DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        if (Status == DocumentStatus.Unsupported)
            throw new InvalidOperationException("Cannot transition an Unsupported document to NeedsReview.");
        if (Level < ProcessingLevel.L1Parsed)
            throw new InvalidOperationException("Document must be parsed (L1Parsed) before it can be marked NeedsReview.");

        ArgumentException.ThrowIfNullOrWhiteSpace(embeddingModel);
        ArgumentException.ThrowIfNullOrWhiteSpace(indexProfile);

        Level = ProcessingLevel.L2Indexed;
        Status = DocumentStatus.NeedsReview;
        EmbeddingModel = embeddingModel.Trim();
        IndexProfile = indexProfile.Trim();
        ErrorMessage = null;
        IsOutdated = false;
        Touch(nowUtc);
    }

    public void MarkNeedsOcr(IReadOnlyList<string>? warnings = null, DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();

        Level = ProcessingLevel.L0Stored;
        Status = DocumentStatus.NeedsOcr;
        EmbeddingModel = null;
        IndexProfile = null;
        ErrorMessage = null;
        if (warnings is not null)
            _warnings = warnings.ToList();

        Touch(nowUtc);
    }

    public void MarkFailed(string safeMessage, DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        ArgumentException.ThrowIfNullOrWhiteSpace(safeMessage);

        Status = DocumentStatus.Failed;
        ErrorMessage = safeMessage.Trim();
        Touch(nowUtc);
    }

    public bool UpdateAcl(AccessControlList newAcl, DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        ArgumentNullException.ThrowIfNull(newAcl);

        var currentSet = Acl.AllowedPrincipals.ToHashSet();
        var nextSet = newAcl.AllowedPrincipals.ToHashSet();
        if (currentSet.SetEquals(nextSet))
            return false;

        Acl = newAcl;
        var timestamp = Touch(nowUtc);
        RaiseDomainEvent(new DocumentAclUpdated(Id, timestamp));
        return true;
    }

    public bool ApplyAclOverride(AccessControlList newAcl, string updatedBySubject, DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        ArgumentNullException.ThrowIfNull(newAcl);
        ArgumentException.ThrowIfNullOrWhiteSpace(updatedBySubject);

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        IsAclOverridden = true;
        AclOverriddenBy = updatedBySubject.Trim();
        AclOverriddenAtUtc = now;

        var currentSet = Acl.AllowedPrincipals.ToHashSet();
        var nextSet = newAcl.AllowedPrincipals.ToHashSet();
        if (currentSet.SetEquals(nextSet))
        {
            Touch(now);
            return false;
        }

        Acl = newAcl;
        var timestamp = Touch(now);
        RaiseDomainEvent(new DocumentAclUpdated(Id, timestamp));
        return true;
    }

    public void UpdateMetadata(IReadOnlyDictionary<string, string> metadata, DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        ArgumentNullException.ThrowIfNull(metadata);

        foreach (var key in metadata.Keys)
        {
            if (ForbiddenMetadataKeys.Contains(key))
                throw new InvalidOperationException($"Metadata key '{key}' is forbidden because metadata cannot mutate ACL.");
        }

        _metadata = new Dictionary<string, string>(metadata, StringComparer.OrdinalIgnoreCase);
        Touch(nowUtc);
    }

    public void ApplyExtractedFields(
        IReadOnlyList<ExtractedFieldInput> fields,
        string extractorVersion,
        DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentException.ThrowIfNullOrWhiteSpace(extractorVersion);

        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        var incomingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var input in fields)
        {
            if (ForbiddenMetadataKeys.Contains(input.FieldName))
                throw new InvalidOperationException($"Metadata key '{input.FieldName}' is forbidden because metadata cannot mutate ACL.");

            var key = input.FieldName.Trim();
            incomingNames.Add(key);

            var existing = _extractedFields.FirstOrDefault(f =>
                string.Equals(f.FieldName, key, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                if (existing.IsHumanCorrected)
                    continue;

                existing.UpdateFromExtraction(input, extractorVersion, timestamp);
            }
            else
            {
                _extractedFields.Add(ExtractedField.Create(
                    Guid.NewGuid(),
                    Id,
                    input,
                    extractorVersion,
                    timestamp));
            }
        }

        _extractedFields.RemoveAll(f => !f.IsHumanCorrected && !incomingNames.Contains(f.FieldName));

        var updatedMetadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in _extractedFields)
        {
            var effectiveValue = string.IsNullOrWhiteSpace(field.NormalizedValue)
                ? field.Value
                : field.NormalizedValue;
            updatedMetadata[field.FieldName] = effectiveValue;
        }

        _metadata = updatedMetadata;
        ExtractorVersion = extractorVersion.Trim();
        Touch(timestamp);
    }

    public void ApplyHumanFieldCorrection(
        string fieldName,
        string correctedValue,
        string? normalizedValue,
        string correctedBy,
        DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);
        if (ForbiddenMetadataKeys.Contains(fieldName))
            throw new InvalidOperationException($"Metadata key '{fieldName}' is forbidden because metadata cannot mutate ACL.");

        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        var existing = _extractedFields.FirstOrDefault(f =>
            string.Equals(f.FieldName, fieldName.Trim(), StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.ApplyHumanCorrection(correctedValue, normalizedValue, correctedBy, timestamp);
        }
        else
        {
            var created = ExtractedField.Create(
                Guid.NewGuid(),
                Id,
                new ExtractedFieldInput(
                    fieldName.Trim(),
                    correctedValue.Trim(),
                    normalizedValue?.Trim(),
                    1.0,
                    ExtractionMethod.HumanCorrection,
                    1,
                    null,
                    false),
                ExtractorVersion ?? "1.0.0",
                timestamp);
            created.ApplyHumanCorrection(correctedValue, normalizedValue, correctedBy, timestamp);
            _extractedFields.Add(created);
        }

        _metadata[fieldName.Trim()] = string.IsNullOrWhiteSpace(normalizedValue)
            ? correctedValue.Trim()
            : normalizedValue.Trim();
        Touch(timestamp);
    }

    public void ReplaceContent(
        BlobHash blobHash,
        ContentHash contentHash,
        ByteSize size,
        MimeType detectedMimeType,
        string fileName,
        string extension,
        string declaredMimeType,
        string title,
        IReadOnlyList<string>? warnings = null,
        DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        ArgumentNullException.ThrowIfNull(blobHash);
        ArgumentNullException.ThrowIfNull(contentHash);
        ArgumentNullException.ThrowIfNull(size);
        ArgumentNullException.ThrowIfNull(detectedMimeType);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        BlobHash = blobHash;
        ContentHash = contentHash;
        Size = size;
        DetectedMimeType = detectedMimeType;
        FileName = fileName.Trim();
        Extension = extension.Trim().ToLowerInvariant();
        DeclaredMimeType = declaredMimeType.Trim().ToLowerInvariant();
        Title = title.Trim();
        Level = ProcessingLevel.L0Stored;
        Status = DocumentStatus.Pending;
        IsOutdated = false;
        ErrorMessage = null;
        _warnings = warnings?.ToList() ?? [];
        Touch(nowUtc);
    }

    public void MarkOutdated(DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        IsOutdated = true;
        Touch(nowUtc);
    }

    public void SetRevisionStatus(
        Guid? revisionGroupId,
        string? revisionLabel,
        bool isCurrentRevision,
        DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        RevisionGroupId = revisionGroupId;
        RevisionLabel = string.IsNullOrWhiteSpace(revisionLabel) ? null : revisionLabel.Trim();
        IsCurrentRevision = isCurrentRevision;
        Touch(nowUtc);
    }

    public void MarkDeleted(DateTimeOffset? nowUtc = null)
    {
        EnsureNotDeleted();
        Status = DocumentStatus.Deleted;
        var timestamp = Touch(nowUtc);
        RaiseDomainEvent(new DocumentDeleted(Id, BlobHash, timestamp));
    }

    private void EnsureNotDeleted()
    {
        if (Status == DocumentStatus.Deleted)
            throw new InvalidOperationException("Cannot mutate a deleted document.");
    }

    private DateTimeOffset Touch(DateTimeOffset? nowUtc)
    {
        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        UpdatedAtUtc = timestamp;
        Version++;
        return timestamp;
    }
}

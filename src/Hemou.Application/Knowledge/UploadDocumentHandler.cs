using Hemou.Application.Common;
using Hemou.Application.Knowledge.Formats;
using Hemou.Domain.Knowledge;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Knowledge;

public sealed class UploadDocumentHandler(
    IUploadSettingsProvider uploadSettingsProvider,
    IContentSniffer contentSniffer,
    IFormatRegistry formatRegistry,
    IBlobStore blobStore,
    IStoredBlobRepository storedBlobRepository,
    IDocumentRepository documentRepository,
    IIngestionJobRepository jobRepository,
    IUnitOfWork unitOfWork,
    IIngestionWakeupSignal wakeupSignal)
    : ICommandHandler<UploadDocumentCommand, Result<UploadDocumentResult>>
{
    private const string UploadSourceName = "upload";

    public async ValueTask<Result<UploadDocumentResult>> Handle(
        UploadDocumentCommand command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.FileName))
        {
            return Result.Failure<UploadDocumentResult>(new DomainError(
                "ingestion.upload_invalid_file",
                "File name is required."));
        }

        if (string.IsNullOrWhiteSpace(command.UploaderSubject))
        {
            return Result.Failure<UploadDocumentResult>(new DomainError(
                "ingestion.upload_unauthorized",
                "Authenticated uploader identity is required."));
        }

        var settings = uploadSettingsProvider.GetSettings();
        if (command.ReportedLength.HasValue && command.ReportedLength.Value > settings.MaxUploadBytes)
        {
            return Result.Failure<UploadDocumentResult>(new DomainError(
                "ingestion.upload_too_large",
                $"Upload exceeds maximum allowed size of {settings.MaxUploadBytes} bytes."));
        }

        var safeFileName = Path.GetFileName(command.FileName.Trim());
        if (string.IsNullOrWhiteSpace(safeFileName))
        {
            return Result.Failure<UploadDocumentResult>(new DomainError(
                "ingestion.upload_invalid_file",
                "File name is invalid."));
        }

        await using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long totalRead = 0;
        int read;
        while ((read = await command.Content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            totalRead += read;
            if (totalRead > settings.MaxUploadBytes)
            {
                return Result.Failure<UploadDocumentResult>(new DomainError(
                    "ingestion.upload_too_large",
                    $"Upload exceeds maximum allowed size of {settings.MaxUploadBytes} bytes."));
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        if (totalRead == 0)
        {
            return Result.Failure<UploadDocumentResult>(new DomainError(
                "ingestion.upload_invalid_file",
                "Uploaded file cannot be empty."));
        }

        buffer.Position = 0;
        var sniff = await contentSniffer.SniffAsync(buffer, safeFileName, cancellationToken);
        if (sniff.IsMismatch)
        {
            return Result.Failure<UploadDocumentResult>(new DomainError(
                "ingestion.upload_spoofed_extension",
                sniff.Warning ?? $"File extension '{sniff.DeclaredExtension}' does not match detected content type '{sniff.DetectedMimeType}'."));
        }

        var decision = formatRegistry.Resolve(sniff.DeclaredExtension, sniff.DetectedMimeType, totalRead);
        if (!decision.IsSupported || decision.Definition is null)
        {
            return Result.Failure<UploadDocumentResult>(new DomainError(
                "ingestion.upload_unsupported_format",
                $"Unsupported file format '{sniff.DetectedMimeType}' (reason: {decision.Reason})."));
        }

        buffer.Position = 0;
        var blobDesc = await blobStore.PutAsync(buffer, cancellationToken);
        var detectedMime = MimeType.Parse(sniff.DetectedMimeType);

        var existingBlob = await storedBlobRepository.GetAsync(blobDesc.Hash, cancellationToken);
        if (existingBlob is null)
            storedBlobRepository.Add(StoredBlob.Create(blobDesc.Hash, blobDesc.Size, detectedMime));
        else
            existingBlob.AddReference();

        var principals = BuildUploadPrincipals(settings, command.UploaderSubject);
        var acl = AccessControlList.Create(principals);

        var docId = Guid.NewGuid();
        var title = Path.GetFileNameWithoutExtension(safeFileName);
        if (string.IsNullOrWhiteSpace(title))
            title = safeFileName;

        var document = Document.StoreAtL0(
            docId,
            UploadSourceName,
            docId.ToString("N"),
            title,
            safeFileName,
            sniff.DeclaredExtension,
            string.IsNullOrWhiteSpace(command.DeclaredContentType) ? sniff.DetectedMimeType : command.DeclaredContentType.Trim(),
            detectedMime,
            blobDesc.Size,
            blobDesc.Hash,
            ContentHash.Parse(blobDesc.Hash.Value),
            acl);

        documentRepository.Add(document);

        var jobId = Guid.NewGuid();
        var job = IngestionJob.CreateSingleDocument(jobId, UploadSourceName, docId, command.UploaderSubject);
        jobRepository.Add(job);

        await unitOfWork.SaveChangesAsync(cancellationToken);
        wakeupSignal.Signal();

        return Result.Success(new UploadDocumentResult(
            jobId,
            docId,
            safeFileName,
            sniff.DetectedMimeType,
            sniff.DeclaredExtension,
            decision.Definition.Name,
            job.Status.ToString()));
    }

    private static Principal[] BuildUploadPrincipals(UploadSettings settings, string uploaderSubject)
    {
        var list = new List<Principal>
        {
            new(PrincipalKind.User, uploaderSubject.Trim())
        };

        if (settings.DefaultPrincipals.Count > 0)
        {
            foreach (var raw in settings.DefaultPrincipals)
            {
                if (!string.IsNullOrWhiteSpace(raw))
                    list.Add(Principal.Parse(raw));
            }
        }
        else
        {
            list.Add(new Principal(PrincipalKind.Role, "DocumentController"));
        }

        return list.Distinct().ToArray();
    }
}

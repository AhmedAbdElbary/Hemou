using Hemou.Application.Common;
using Hemou.Application.Knowledge.Extraction;
using Hemou.Application.Knowledge.Formats;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Knowledge;

public sealed class ReprocessDocumentsHandler(
    IDocumentRepository documentRepository,
    IIngestionJobRepository jobRepository,
    IIngestionSourceRegistry sourceRegistry,
    IFormatRegistry formatRegistry,
    IDocumentParserResolver parserResolver,
    IDocumentClassifier classifier,
    IMetadataExtractor metadataExtractor,
    IUnitOfWork unitOfWork,
    IIngestionWakeupSignal wakeupSignal)
    : ICommandHandler<ReprocessDocumentsCommand, Result<IReadOnlyList<Guid>>>
{
    private const string UploadSourceName = "upload";

    public async ValueTask<Result<IReadOnlyList<Guid>>> Handle(
        ReprocessDocumentsCommand command,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(command.Source) &&
            !string.Equals(command.Source, UploadSourceName, StringComparison.Ordinal) &&
            sourceRegistry.Get(command.Source) is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(new DomainError(
                "ingestion.unknown_source",
                $"Ingestion source '{command.Source}' is not configured."));
        }

        var allDocs = await documentRepository.ListForReprocessAsync(command.Source, onlyOutdated: false, cancellationToken);
        foreach (var doc in allDocs)
        {
            if (!command.OnlyOutdated)
            {
                doc.MarkOutdated();
                continue;
            }

            var decision = formatRegistry.Resolve(doc.Extension, doc.DetectedMimeType.Value, doc.Size.Value);
            var parser = decision.IsSupported && decision.Definition is not null
                ? parserResolver.Resolve(decision.Definition)
                : null;

            if (parser is not null &&
                (!string.Equals(doc.ParserName, parser.Name, StringComparison.Ordinal) ||
                 !string.Equals(doc.ParserVersion, parser.Version, StringComparison.Ordinal)))
            {
                doc.MarkOutdated();
                continue;
            }

            if (doc.Status is not (DocumentStatus.Unsupported or DocumentStatus.NeedsOcr) &&
                (!string.Equals(doc.ClassifierVersion, classifier.ClassifierVersion, StringComparison.Ordinal) ||
                 !string.Equals(doc.ExtractorVersion, metadataExtractor.ExtractorVersion, StringComparison.Ordinal)))
            {
                doc.MarkOutdated();
            }
        }

        var targetDocs = command.OnlyOutdated
            ? allDocs.Where(d =>
                d.IsOutdated ||
                d.Status is DocumentStatus.Unsupported or DocumentStatus.NeedsOcr or DocumentStatus.Failed).ToList()
            : allDocs.ToList();

        var createdJobIds = new List<Guid>();

        foreach (var uploadDoc in targetDocs.Where(d => string.Equals(d.Source, UploadSourceName, StringComparison.Ordinal)))
        {
            var singleJob = IngestionJob.CreateSingleDocument(
                Guid.NewGuid(),
                UploadSourceName,
                uploadDoc.Id,
                "system:reprocess");
            jobRepository.Add(singleJob);
            createdJobIds.Add(singleJob.Id);
        }

        var targetSources = targetDocs
            .Where(d => !string.Equals(d.Source, UploadSourceName, StringComparison.Ordinal))
            .Select(d => d.Source)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (targetSources.Count == 0 &&
            !string.IsNullOrWhiteSpace(command.Source) &&
            !string.Equals(command.Source, UploadSourceName, StringComparison.Ordinal))
        {
            targetSources.Add(command.Source);
        }

        foreach (var source in targetSources)
        {
            if (await jobRepository.HasActiveJobForSourceAsync(source, cancellationToken))
                continue;

            var job = IngestionJob.Create(Guid.NewGuid(), source, IngestionJobKind.Reprocess);
            jobRepository.Add(job);
            createdJobIds.Add(job.Id);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (createdJobIds.Count > 0)
            wakeupSignal.Signal();

        return Result.Success<IReadOnlyList<Guid>>(createdJobIds);
    }
}

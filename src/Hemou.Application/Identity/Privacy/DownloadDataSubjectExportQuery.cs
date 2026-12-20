using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Identity.Privacy;

public sealed record DownloadDataSubjectExportQuery(Guid RequestId)
    : IQuery<Result<DataSubjectExportFileDto>>;

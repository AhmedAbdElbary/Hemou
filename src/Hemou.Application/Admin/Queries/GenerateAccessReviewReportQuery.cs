using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed record GenerateAccessReviewReportQuery(
    AccessReviewExportFormat Format = AccessReviewExportFormat.Json)
    : IQuery<Result<AccessReviewExportResult>>;

using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Identity.Privacy;

public sealed record ListDataSubjectRequestsQuery(string? SubjectId)
    : IQuery<Result<IReadOnlyList<DataSubjectRequestDto>>>;

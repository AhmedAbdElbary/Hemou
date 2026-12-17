using System.Diagnostics;
using Hemou.Application.Common;
using Hemou.Application.Identity.Contracts;
using Hemou.Domain.Identity;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Identity.Privacy;

public sealed class DeleteUserDataHandler(
    IDataSubjectRequestRepository repository,
    ICurrentUserAccessor currentUserAccessor,
    IIntegrationEventOutbox outbox,
    TimeProvider? timeProvider = null)
    : ICommandHandler<DeleteUserDataCommand, Result<DataSubjectRequestDto>>
{
    public async ValueTask<Result<DataSubjectRequestDto>> Handle(
        DeleteUserDataCommand command,
        CancellationToken cancellationToken)
    {
        var currentUser = currentUserAccessor.GetCurrentUser();
        if (currentUser is null)
        {
            return Result.Failure<DataSubjectRequestDto>(
                new DomainError("privacy.unauthorized", "Authentication is required."));
        }

        var targetSubjectId = string.IsNullOrWhiteSpace(command.SubjectId)
            ? currentUser.Subject
            : command.SubjectId.Trim();

        var isSelf = string.Equals(targetSubjectId, currentUser.Subject, StringComparison.Ordinal);
        if (!isSelf && !currentUser.HasRole(HemouRole.Admin))
        {
            return Result.Failure<DataSubjectRequestDto>(
                new DomainError("privacy.forbidden", "Only Admin may create a data subject request for another user."));
        }

        var nowUtc = (timeProvider ?? TimeProvider.System).GetUtcNow().ToUniversalTime();
        var request = DataSubjectRequest.CreateDeletion(
            DataSubjectRequestId.New(),
            targetSubjectId,
            currentUser.Subject,
            command.Reason,
            nowUtc);

        await repository.AddAsync(request, cancellationToken);

        var aliases = (isSelf
                ? currentUserAccessor.GetCurrentUserAliases()
                : command.SubjectAliases ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Select(a => a.Trim())
            .Where(a => a.Length >= 3 && !string.Equals(a, targetSubjectId, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var correlationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D");
        outbox.Enqueue(new UserDataDeletionRequestedV1(
            Guid.NewGuid(),
            nowUtc,
            correlationId,
            request.Id.Value,
            targetSubjectId,
            currentUser.Subject,
            nowUtc,
            aliases));

        if (!isSelf)
        {
            outbox.Enqueue(new DataSubjectRequestActionedV1(
                Guid.NewGuid(),
                nowUtc,
                correlationId,
                currentUser.Subject,
                targetSubjectId,
                nameof(DataSubjectRequestType.Delete),
                request.Id.Value));
        }

        return Result.Success(ToDto(request));
    }

    private static DataSubjectRequestDto ToDto(DataSubjectRequest request) =>
        new(
            request.Id.Value,
            request.RequestType.ToString(),
            request.SubjectId,
            request.Status.ToString(),
            request.RequestedBy,
            request.RequestedAtUtc,
            request.CompletedAtUtc,
            request.FailureReason,
            request.CompletedSteps.ToArray());
}

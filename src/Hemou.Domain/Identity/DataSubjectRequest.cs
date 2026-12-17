using Hemou.SharedKernel;

namespace Hemou.Domain.Identity;

public sealed class DataSubjectRequest : AggregateRoot<DataSubjectRequestId>
{
    public const string StepConversation = "conversation";
    public const string StepWorkflow = "workflow";
    public const string StepKnowledgeRetrieval = "knowledge_retrieval";
    public const string StepAudit = "audit";

    public static readonly IReadOnlyList<string> AllDeletionSteps =
    [
        StepConversation,
        StepWorkflow,
        StepKnowledgeRetrieval,
        StepAudit
    ];

    private readonly List<string> _completedSteps = [];

    private DataSubjectRequest() : base(new DataSubjectRequestId(Guid.Empty))
    {
        SubjectId = string.Empty;
        RequestedBy = string.Empty;
    }

    private DataSubjectRequest(
        DataSubjectRequestId id,
        string subjectId,
        DataSubjectRequestType requestType,
        DataSubjectRequestStatus status,
        string requestedBy,
        DateTimeOffset requestedAtUtc,
        DateTimeOffset? completedAtUtc,
        string? reason)
        : base(id)
    {
        SubjectId = subjectId;
        RequestType = requestType;
        Status = status;
        RequestedBy = requestedBy;
        RequestedAtUtc = requestedAtUtc;
        CompletedAtUtc = completedAtUtc;
        Reason = reason;
    }

    public string SubjectId { get; private set; }
    public DataSubjectRequestType RequestType { get; private set; }
    public DataSubjectRequestStatus Status { get; private set; }
    public string RequestedBy { get; private set; }
    public DateTimeOffset RequestedAtUtc { get; private set; }
    public DateTimeOffset? CompletedAtUtc { get; private set; }
    public string? FailureReason { get; private set; }
    public string? Reason { get; private set; }
    public IReadOnlyList<string> CompletedSteps => _completedSteps;

    public static DataSubjectRequest CreateExport(
        DataSubjectRequestId id,
        string subjectId,
        string requestedBy,
        string? reason = null,
        DateTimeOffset? nowUtc = null)
    {
        ValidateInputs(id, subjectId, requestedBy);
        var timestamp = (nowUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var trimmedSubject = subjectId.Trim();
        var trimmedRequester = requestedBy.Trim();
        var trimmedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        var request = new DataSubjectRequest(
            id,
            trimmedSubject,
            DataSubjectRequestType.Export,
            DataSubjectRequestStatus.Completed,
            trimmedRequester,
            timestamp,
            timestamp,
            trimmedReason);

        request.RaiseDomainEvent(new DataSubjectExportCompleted(
            id.Value,
            trimmedSubject,
            trimmedRequester,
            timestamp));

        return request;
    }

    public static DataSubjectRequest CreateDeletion(
        DataSubjectRequestId id,
        string subjectId,
        string requestedBy,
        string? reason = null,
        DateTimeOffset? nowUtc = null)
    {
        ValidateInputs(id, subjectId, requestedBy);
        var timestamp = (nowUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var trimmedSubject = subjectId.Trim();
        var trimmedRequester = requestedBy.Trim();
        var trimmedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        var request = new DataSubjectRequest(
            id,
            trimmedSubject,
            DataSubjectRequestType.Delete,
            DataSubjectRequestStatus.InProgress,
            trimmedRequester,
            timestamp,
            null,
            trimmedReason);

        request.RaiseDomainEvent(new DataSubjectDeletionRequested(
            id.Value,
            trimmedSubject,
            trimmedRequester,
            timestamp));

        return request;
    }

    public bool RecordStepCompleted(string stepName, DateTimeOffset? nowUtc = null)
    {
        if (RequestType != DataSubjectRequestType.Delete)
            throw new InvalidOperationException("Deletion steps can only be recorded on Delete requests.");
        if (string.IsNullOrWhiteSpace(stepName))
            throw new ArgumentException("Step name is required.", nameof(stepName));
        if (Status == DataSubjectRequestStatus.Failed)
            return false;

        var normalized = stepName.Trim();
        if (!_completedSteps.Contains(normalized, StringComparer.Ordinal))
            _completedSteps.Add(normalized);

        if (Status != DataSubjectRequestStatus.Completed &&
            AllDeletionSteps.All(s => _completedSteps.Contains(s, StringComparer.Ordinal)))
        {
            var timestamp = (nowUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
            Status = DataSubjectRequestStatus.Completed;
            CompletedAtUtc = timestamp;
            RaiseDomainEvent(new DataSubjectDeletionCompleted(Id.Value, SubjectId, timestamp));
            return true;
        }

        return false;
    }

    public void MarkFailed(string failureReason, DateTimeOffset? nowUtc = null)
    {
        if (string.IsNullOrWhiteSpace(failureReason))
            throw new ArgumentException("Failure reason is required.", nameof(failureReason));
        if (Status == DataSubjectRequestStatus.Completed)
            throw new InvalidOperationException("Cannot mark a completed DSR as failed.");

        Status = DataSubjectRequestStatus.Failed;
        FailureReason = failureReason.Trim();
        CompletedAtUtc = (nowUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
    }

    private static void ValidateInputs(DataSubjectRequestId id, string subjectId, string requestedBy)
    {
        if (id.Value == Guid.Empty)
            throw new ArgumentException("DataSubjectRequestId cannot be empty.", nameof(id));
        if (string.IsNullOrWhiteSpace(subjectId))
            throw new ArgumentException("SubjectId is required.", nameof(subjectId));
        if (string.IsNullOrWhiteSpace(requestedBy))
            throw new ArgumentException("RequestedBy is required.", nameof(requestedBy));
    }
}

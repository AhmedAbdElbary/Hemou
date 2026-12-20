namespace Hemou.Api.Endpoints;

public sealed record CreateDataSubjectRequestBody(
    string Type,
    string? SubjectId,
    string? Reason,
    IReadOnlyList<string>? SubjectAliases = null);

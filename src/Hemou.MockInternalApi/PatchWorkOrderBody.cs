namespace Hemou.MockInternalApi;

public sealed record PatchWorkOrderBody(
    string? Title = null,
    string? Priority = null,
    string? Status = null,
    string? AssignedTeam = null,
    DateOnly? DueDate = null);

namespace Hemou.Application.Retrieval.Contracts;

public sealed record SourceIdentityDto(
    string SourceContext,
    Guid SourceEntityId);

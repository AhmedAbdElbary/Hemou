namespace Hemou.Application.Admin;

public sealed record AccessReviewObservedPrincipalsSectionDto(
    string Description,
    string Source,
    IReadOnlyList<ObservedPrincipalDto> Items);

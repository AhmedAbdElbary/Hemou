namespace Hemou.Application.Admin;

public sealed record AccessReviewAclGrantsSectionDto(
    string Description,
    string Source,
    IReadOnlyList<PrincipalAclGrantDto> Items);

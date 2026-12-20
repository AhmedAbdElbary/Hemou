namespace Hemou.Application.Admin;

public sealed record AccessReviewRoleMatrixSectionDto(
    string Description,
    string Source,
    IReadOnlyList<RolePermissionEntryDto> Items);

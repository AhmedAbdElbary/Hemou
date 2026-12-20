namespace Hemou.Application.Admin;

public sealed record RolePermissionEntryDto(
    string Role,
    IReadOnlyList<string> Policies,
    IReadOnlyList<string> Capabilities,
    string Notes);

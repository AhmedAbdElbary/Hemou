namespace Hemou.Api.Endpoints;

public sealed record UpdateAclOverrideRequest(IReadOnlyList<string> AllowedPrincipals);

namespace Hemou.Infrastructure.Identity;

public static class HemouAuthorizationPolicies
{
    public const string RequireReader = "RequireReader";
    public const string RequireEngineer = "RequireEngineer";
    public const string RequireDocumentController = "RequireDocumentController";
    public const string RequireApprover = "RequireApprover";
    public const string RequireAdmin = "RequireAdmin";
}

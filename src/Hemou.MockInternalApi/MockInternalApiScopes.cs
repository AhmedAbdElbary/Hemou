namespace Hemou.MockInternalApi;

public static class MockInternalApiScopes
{
    public const string AssetsRead = "assets:read";
    public const string WorkOrdersRead = "workorders:read";
    public const string ChangeRequestsRead = "changerequests:read";

    // Reserved for M5 write tools
    public const string AssetsWrite = "assets:write";
    public const string WorkOrdersWrite = "workorders:write";
    public const string ChangeRequestsWrite = "changerequests:write";
}

namespace Hemou.MockInternalApi;

public sealed class MockEnterpriseCatalog
{
    private static readonly IReadOnlyList<AssetRecord> Assets =
    [
        new(
            "P-101",
            "Main Process Centrifugal Pump Skid",
            "Rotating Equipment",
            "Unit 100 - Hydrocarbon Feed",
            "Running",
            "Sulzer Pumps",
            "16.0 bar",
            "120 m3/h",
            new DateOnly(2026, 9, 15)),
        new(
            "V-201",
            "Feed Surge Control Valve",
            "Valves & Actuators",
            "Unit 200 - Separator",
            "Running",
            "Fisher Controls",
            "25.0 bar",
            "85 m3/h",
            new DateOnly(2026, 10, 2)),
        new(
            "HX-301",
            "Shell & Tube Preheater",
            "Heat Exchangers",
            "Unit 300 - Recovery",
            "Standby",
            "Alfa Laval",
            "12.5 bar",
            "200 m3/h",
            new DateOnly(2026, 8, 20))
    ];

    private static readonly IReadOnlyList<WorkOrderRecord> WorkOrders =
    [
        new(
            "WO-1001",
            "P-101",
            "Inspect mechanical seal and bearing vibration",
            "High",
            "Open",
            "Rotating Maintenance",
            new DateOnly(2026, 12, 10)),
        new(
            "WO-1002",
            "P-101",
            "Replace suction strainer differential pressure gauge",
            "Medium",
            "Scheduled",
            "Instrumentation",
            new DateOnly(2026, 12, 18)),
        new(
            "WO-1003",
            "V-201",
            "Calibrate pneumatic positioner",
            "Low",
            "Completed",
            "Instrumentation",
            new DateOnly(2026, 11, 5))
    ];

    private static readonly IReadOnlyList<ChangeRequestRecord> ChangeRequests =
    [
        new(
            "CR-501",
            "P-101",
            "Upgrade P-101 impeller metallurgy to Duplex SS",
            "PendingApproval",
            "engineer@hemou.local",
            "Mitigate cavitation pitting observed during Q3 turnaround.",
            new DateOnly(2026, 11, 12)),
        new(
            "CR-502",
            "HX-301",
            "Update tube bundle cleaning interval to 12 months",
            "Approved",
            "doccontrol@hemou.local",
            "Extend maintenance interval based on fouling trend.",
            new DateOnly(2026, 10, 28))
    ];

    public IReadOnlyList<AssetRecord> ListAllAssets() => Assets;

    public IReadOnlyList<ChangeRequestRecord> ListAllChangeRequests() => ChangeRequests;

    public AssetRecord? GetAsset(string tag) =>
        Assets.FirstOrDefault(a => string.Equals(a.Tag, tag, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<WorkOrderRecord> ListWorkOrders(string? assetTag) =>
        string.IsNullOrWhiteSpace(assetTag)
            ? WorkOrders
            : WorkOrders.Where(w => string.Equals(w.AssetTag, assetTag.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();

    public ChangeRequestRecord? GetChangeRequest(string id) =>
        ChangeRequests.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
}

using Hemou.Application.Workflow;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Workflow;

namespace Hemou.Infrastructure.Workflow;

public sealed class InMemoryToolRegistry : IToolRegistry, IReadToolCatalog, IWorkflowToolCatalog
{
    private readonly Dictionary<string, ToolDefinition> _tools;
    private readonly IToolsSettingsProvider _settingsProvider;

    public InMemoryToolRegistry(
        IToolsSettingsProvider settingsProvider,
        IEnumerable<ToolDefinition>? additionalDefinitions = null)
    {
        _settingsProvider = settingsProvider;

        var defaults = new ToolDefinition[]
        {
            new(
                "get_asset_details",
                "Fetch enterprise asset details by equipment tag (e.g., P-101).",
                """{"type":"object","properties":{"tag":{"type":"string","minLength":1}},"required":["tag"],"additionalProperties":false}""",
                ToolClassification.Read,
                ["assets:read"]),
            new(
                "list_work_orders",
                "List maintenance work orders for an asset tag (e.g., P-101).",
                """{"type":"object","properties":{"assetTag":{"type":"string","minLength":1}},"required":["assetTag"],"additionalProperties":false}""",
                ToolClassification.Read,
                ["workorders:read"]),
            new(
                "get_change_request",
                "Fetch an engineering change request by ID (e.g., CR-501).",
                """{"type":"object","properties":{"id":{"type":"string","minLength":1}},"required":["id"],"additionalProperties":false}""",
                ToolClassification.Read,
                ["changerequests:read"]),
            new(
                "create_work_order",
                "Create a maintenance work order (M5 write tool; blocked in M4).",
                """{"type":"object","properties":{"assetTag":{"type":"string","minLength":1},"title":{"type":"string","minLength":1}},"required":["assetTag","title"],"additionalProperties":false}""",
                ToolClassification.Write,
                ["workorders:write"]),
            new(
                "create_change_request",
                "Create a new engineering change request for an enterprise asset.",
                """{"type":"object","properties":{"assetTag":{"type":"string","minLength":1},"title":{"type":"string","minLength":1},"summary":{"type":"string","minLength":1},"requestedBy":{"type":"string"}},"required":["assetTag","title","summary"],"additionalProperties":false}""",
                ToolClassification.Write,
                ["changerequests:write"]),
            new(
                "update_work_order",
                "Update an existing maintenance work order.",
                """{"type":"object","properties":{"id":{"type":"string","minLength":1},"title":{"type":"string","minLength":1},"priority":{"type":"string","minLength":1},"status":{"type":"string","minLength":1},"assignedTeam":{"type":"string","minLength":1},"dueDate":{"type":"string","minLength":1}},"required":["id"],"additionalProperties":false}""",
                ToolClassification.Write,
                ["workorders:write"])
        };

        _tools = new Dictionary<string, ToolDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in defaults)
            _tools[def.Name] = def;

        if (additionalDefinitions is not null)
        {
            foreach (var def in additionalDefinitions)
                _tools[def.Name] = def;
        }
    }

    public ToolDefinition? Get(string name) =>
        string.IsNullOrWhiteSpace(name) ? null : _tools.GetValueOrDefault(name.Trim());

    public IReadOnlyList<ToolDefinition> ListAll() => _tools.Values.ToArray();

    public IReadOnlyList<ToolDescriptorDto> ListEnabledReadTools()
    {
        var settings = _settingsProvider.GetSettings();
        return _tools.Values
            .Where(t => t.Classification == ToolClassification.Read && settings.IsEnabled(t.Name))
            .Select(t => new ToolDescriptorDto(t.Name, t.Description, t.ParametersSchemaJson))
            .ToArray();
    }

    public IReadOnlyList<ToolDescriptorDto> ListEnabledTools()
    {
        var settings = _settingsProvider.GetSettings();
        return _tools.Values
            .Where(t => settings.IsEnabled(t.Name) &&
                        !string.Equals(t.Name, "create_work_order", StringComparison.OrdinalIgnoreCase))
            .Select(t => new ToolDescriptorDto(t.Name, t.Description, t.ParametersSchemaJson, t.Classification == ToolClassification.Write))
            .ToArray();
    }
}

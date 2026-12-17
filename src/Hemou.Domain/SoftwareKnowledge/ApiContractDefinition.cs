namespace Hemou.Domain.SoftwareKnowledge;

/// <summary>The successfully parsed content of a contract file.</summary>
public sealed record ApiContractDefinition(
    ContractKind Kind,
    ContractVersion Version,
    string? Title,
    IReadOnlyList<SecuritySchemeDefinition> SecuritySchemes,
    IReadOnlyList<ApiOperationDescriptor> Operations);
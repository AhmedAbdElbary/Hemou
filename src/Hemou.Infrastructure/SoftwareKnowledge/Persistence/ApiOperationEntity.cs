namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class ApiOperationEntity
{
    public Guid Id { get; set; }
    public Guid ApiContractId { get; set; }
    public string OperationKind { get; set; } = string.Empty;
    public string Identifier { get; set; } = string.Empty;
    public string? MethodOrDirection { get; set; }
    public string? PathOrTopic { get; set; }
    public string? Summary { get; set; }
    public string? RequestSchemaJson { get; set; }
    public string? ResponseSchemaJson { get; set; }
    public string EffectiveAuthRequirementsJson { get; set; } = string.Empty;
    public string[] AllowedPrincipals { get; set; } = [];
    public ApiContractEntity? ApiContract { get; set; }
}
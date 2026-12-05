namespace Hemou.Infrastructure.Admin;

public sealed record AdminTemplateDto(
    string Id,
    string DocumentType,
    IReadOnlyList<string> SignatureRules,
    IReadOnlyList<AdminTemplateZoneDto> Zones);

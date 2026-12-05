namespace Hemou.Application.Admin;

public sealed record AdminTemplateDto(
    string Id,
    string DocumentType,
    IReadOnlyList<string> SignatureRules,
    IReadOnlyList<AdminTemplateZoneDto> Zones);

namespace Hemou.Domain.Knowledge.Intelligence;

public sealed record TitleBlockTemplate(
    string Id,
    IReadOnlyList<string> SignatureRules,
    IReadOnlyList<TitleBlockZone> Zones);

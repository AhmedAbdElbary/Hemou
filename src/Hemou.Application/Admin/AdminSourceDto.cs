using Hemou.Domain.Knowledge;

namespace Hemou.Application.Admin;

public sealed record AdminSourceDto(
    string Name,
    string Kind,
    string RootPath,
    string IndexProfile,
    IReadOnlyList<string> AllowedPrincipals,
    bool Enabled,
    DateTimeOffset UpdatedAtUtc,
    bool AllowExternalAiEgress = false,
    DataClassification DataClassification = DataClassification.Internal,
    bool PiiRedactionBeforeExternal = true);

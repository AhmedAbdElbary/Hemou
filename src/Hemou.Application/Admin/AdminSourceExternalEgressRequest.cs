using Hemou.Domain.Knowledge;

namespace Hemou.Application.Admin;

public sealed record AdminSourceExternalEgressRequest(
    bool AllowExternalAiEgress,
    DataClassification DataClassification,
    bool PiiRedactionBeforeExternal);

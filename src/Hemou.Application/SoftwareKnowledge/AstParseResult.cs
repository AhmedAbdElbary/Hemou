using Hemou.Domain.SoftwareKnowledge;

namespace Hemou.Application.SoftwareKnowledge;

public sealed record AstParseResult(
    IReadOnlyList<SymbolDescriptor> Symbols,
    bool HasErrors);

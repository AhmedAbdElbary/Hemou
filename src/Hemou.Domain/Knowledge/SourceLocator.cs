namespace Hemou.Domain.Knowledge;

/// <summary>
/// Generalized provenance Value Object stored as JSONB in Postgres.
/// Track A sets SectionPath + PageNumber; Track B sets SymbolName + StartLine/EndLine.
/// </summary>
public sealed record SourceLocator(
    string? SectionPath = null,
    int? PageNumber = null,
    string? SymbolName = null,
    int? StartLine = null,
    int? EndLine = null);

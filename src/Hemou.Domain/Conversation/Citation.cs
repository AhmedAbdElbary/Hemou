namespace Hemou.Domain.Conversation;

public sealed record Citation(
    Guid ChunkId,
    Guid DocumentId,
    string Title,
    string? DocNumber,
    string? Revision,
    string? SectionOrClause,
    int? Page,
    double? BboxLeft,
    double? BboxBottom,
    double? BboxRight,
    double? BboxTop,
    string QuoteSnippet,
    CodeCitation? Code = null,
    string? IndexProfile = null,
    ApiCitation? Api = null,
    Guid? GraphSeedNodeId = null);

using System.Text.Json.Serialization;

namespace Hemou.Application.Conversation;

public sealed record CitationEventDto(
    Guid ChunkId,
    Guid DocumentId,
    string Title,
    string? DocNumber,
    string? Revision,
    string? Clause,
    int? Page,
    double? BboxLeft,
    double? BboxBottom,
    double? BboxRight,
    double? BboxTop,
    string QuoteSnippet,
    CodeCitationDto? Code = null,
    string IndexProfile = "docs",
    ApiCitationDto? Api = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? GraphSeedNodeId = null);

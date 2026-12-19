using System.Text.Json.Serialization;

namespace Hemou.Infrastructure.Conversation.Persistence;

internal sealed record StoredCitationLocator(
    string Title,
    string? DocNumber,
    string? Revision,
    string? Clause,
    int? Page,
    double? BboxLeft,
    double? BboxBottom,
    double? BboxRight,
    double? BboxTop,
    StoredCodeCitation? Code = null,
    string? IndexProfile = null,
    StoredApiCitation? Api = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? GraphSeedNodeId = null);

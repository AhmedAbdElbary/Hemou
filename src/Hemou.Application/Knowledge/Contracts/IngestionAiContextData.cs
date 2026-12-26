namespace Hemou.Application.Knowledge.Contracts;

public sealed record IngestionAiContextData(
    string SourceName,
    string ProfileName,
    Guid? DocumentId = null);

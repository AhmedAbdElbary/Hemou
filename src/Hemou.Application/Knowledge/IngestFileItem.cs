namespace Hemou.Application.Knowledge;

public sealed record IngestFileItem(
    string ExternalId,
    string FileName,
    Func<Stream> OpenStream);

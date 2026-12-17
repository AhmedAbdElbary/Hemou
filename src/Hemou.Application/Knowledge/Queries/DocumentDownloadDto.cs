namespace Hemou.Application.Knowledge.Queries;

public sealed record DocumentDownloadDto(
    string FileName,
    string ContentType,
    Stream Content);

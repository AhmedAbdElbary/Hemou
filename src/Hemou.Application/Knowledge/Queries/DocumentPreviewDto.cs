namespace Hemou.Application.Knowledge.Queries;

public sealed record DocumentPreviewDto(
    Guid Id,
    string Title,
    string FileName,
    string ContentType,
    string PreviewKind,
    string? TextContent,
    bool SupportsPdfRegionViewer);

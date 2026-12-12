namespace Hemou.Application.Knowledge.Parsing;

public sealed record ExtractedChildDocument(
    string RelativePath,
    string FileName,
    string ContentType,
    string ContentBase64,
    long SizeBytes,
    int Depth = 1);

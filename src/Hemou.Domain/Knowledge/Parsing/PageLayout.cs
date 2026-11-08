namespace Hemou.Domain.Knowledge.Parsing;

public sealed record PageLayout(
    int PageNumber,
    double Width,
    double Height,
    int Rotation,
    IReadOnlyList<WordBoundingBox> Words);

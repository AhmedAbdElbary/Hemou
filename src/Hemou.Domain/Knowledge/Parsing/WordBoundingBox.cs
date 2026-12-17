namespace Hemou.Domain.Knowledge.Parsing;

public sealed record WordBoundingBox(
    string Text,
    double Left,
    double Bottom,
    double Right,
    double Top);

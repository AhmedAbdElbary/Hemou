namespace Hemou.Domain.SoftwareKnowledge;

public sealed record LineRange
{
    public LineRange(int startLine, int endLine)
    {
        if (startLine < 1)
            throw new ArgumentOutOfRangeException(nameof(startLine), startLine, "StartLine must be at least 1.");

        if (endLine < startLine)
            throw new ArgumentOutOfRangeException(nameof(endLine), endLine, "EndLine must be greater than or equal to StartLine.");

        StartLine = startLine;
        EndLine = endLine;
    }

    public int StartLine { get; }
    public int EndLine { get; }
}

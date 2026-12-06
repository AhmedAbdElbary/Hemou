namespace Hemou.Application.Knowledge.Parsing;

public sealed class ArchiveLineageBudget
{
    public int CumulativeEntryCount { get; set; }
    public long CumulativeUncompressedBytes { get; set; }
}

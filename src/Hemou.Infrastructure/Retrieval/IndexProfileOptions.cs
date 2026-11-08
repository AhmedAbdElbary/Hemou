namespace Hemou.Infrastructure.Retrieval;

public sealed class IndexProfileOptions : Dictionary<string, IndexProfileItemOptions>
{
    public const string SectionName = "Hemou:Knowledge:IndexProfiles";
}

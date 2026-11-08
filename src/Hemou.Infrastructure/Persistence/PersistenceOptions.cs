namespace Hemou.Infrastructure.Persistence;

public sealed class PersistenceOptions
{
    public const string SectionName = "Hemou:Persistence";

    public bool RunMigrationsOnStartup { get; init; }
}

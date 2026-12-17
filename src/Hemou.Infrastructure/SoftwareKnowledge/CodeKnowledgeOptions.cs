namespace Hemou.Infrastructure.SoftwareKnowledge;

public sealed class CodeKnowledgeOptions
{
    public const string SectionName = "Hemou:CodeKnowledge";

    public string WorkspaceRoot { get; set; } = ".data/code-knowledge/repos";
    public string SnapshotRoot { get; set; } = ".data/code-knowledge/snapshots";
    public long MaxRepoBytes { get; set; } = 104_857_600;
    public long MaxObjectBytes { get; set; } = 5_242_880;
    public long MaxDownloadBytes { get; set; } = 104_857_600;
    public long MaxWorkspaceDiskBytes { get; set; } = 524_288_000;
    public int MaxFileCount { get; set; } = 10_000;
    public long MaxFileSizeBytes { get; set; } = 1_048_576;
    public int SyncTimeoutSeconds { get; set; } = 120;
    public int DefaultCloneDepth { get; set; } = 1;
    public string AllowedProtocols { get; set; } = "https:file";
    public List<string> ExcludeGlobs { get; set; } = [];
    public List<CodeKnowledgeRepositoryOptions> Repositories { get; set; } = [];
}

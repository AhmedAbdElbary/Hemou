namespace Hemou.Application.SoftwareKnowledge;

/// <summary>
/// One committed file of an immutable contract snapshot bundle. <see cref="IsSymbolicLink"/> entries are kept
/// only so the resolver can reject references to them explicitly.
/// </summary>
public sealed record ContractSnapshotFile(
    string RelativePath,
    string FileHash,
    ReadOnlyMemory<byte> Content,
    bool IsSymbolicLink = false);
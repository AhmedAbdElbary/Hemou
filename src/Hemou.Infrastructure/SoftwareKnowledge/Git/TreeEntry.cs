namespace Hemou.Infrastructure.SoftwareKnowledge.Git;

internal sealed record TreeEntry(string Mode, string Type, string ObjectId, long Size);

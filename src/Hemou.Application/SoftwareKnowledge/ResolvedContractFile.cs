namespace Hemou.Application.SoftwareKnowledge;

/// <summary>A bundle file consumed while parsing a contract (the main file or a referenced/imported file).</summary>
public sealed record ResolvedContractFile(string RelativePath, string FileHash);
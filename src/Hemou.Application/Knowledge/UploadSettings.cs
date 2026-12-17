namespace Hemou.Application.Knowledge;

public sealed record UploadSettings(
    long MaxUploadBytes,
    IReadOnlyList<string> DefaultPrincipals,
    string DefaultIndexProfile = "docs");

using System.Text.Json.Serialization;

namespace Hemou.Infrastructure.Retrieval;

internal sealed record StoredCodeLocator(
    [property: JsonPropertyName("repo")] string Repo,
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("commit_sha")] string CommitSha,
    [property: JsonPropertyName("start_line")] int StartLine,
    [property: JsonPropertyName("end_line")] int EndLine,
    [property: JsonPropertyName("symbol_name")] string? SymbolName);

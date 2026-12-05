using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed class WorkerBackedDocumentParser(
    IsolatedParseWorkerClient workerClient) : IDocumentParser
{
    private static readonly HashSet<string> SupportedParserNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Docx",
        "Xlsx",
        "Pptx",
        "DelimitedText",
        "StructuredData",
        "Html",
        "Email",
        "ZipArchive"
    };

    public string Name => "ParseWorker";
    public string Version => "1.0.0";

    public bool CanParse(FormatDefinition format) =>
        !string.IsNullOrWhiteSpace(format.ParserName) &&
        SupportedParserNames.Contains(format.ParserName);

    public async Task<ParseOutcome> ParseAsync(
        Stream content,
        ParseRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await workerClient.ExtractAsync(content, request, depth: 0, cancellationToken);
        return response.Outcome;
    }
}

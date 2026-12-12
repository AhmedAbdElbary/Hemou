using System.Text.Json;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.ParseWorker;

var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);

var inputJson = await Console.In.ReadToEndAsync();
if (string.IsNullOrWhiteSpace(inputJson))
{
    await WriteResponseAsync(new ParseWorkerResponse(ParseOutcome.Failed("Empty worker request."), []), jsonOptions);
    return 1;
}

ParseWorkerRequest? request;
try
{
    request = JsonSerializer.Deserialize<ParseWorkerRequest>(inputJson, jsonOptions);
}
catch (JsonException ex)
{
    await WriteResponseAsync(new ParseWorkerResponse(ParseOutcome.Failed($"Invalid worker request JSON: {ex.Message}"), []), jsonOptions);
    return 1;
}

if (request is null || string.IsNullOrWhiteSpace(request.InputFilePath) || !File.Exists(request.InputFilePath))
{
    await WriteResponseAsync(new ParseWorkerResponse(ParseOutcome.Failed("Worker input file not found."), []), jsonOptions);
    return 1;
}

var quotaBytes = request.Limits.TempStorageQuotaMb * 1024L * 1024L;
var fileInfo = new FileInfo(request.InputFilePath);
if (fileInfo.Length > quotaBytes)
{
    await WriteResponseAsync(new ParseWorkerResponse(
        ParseOutcome.Failed($"Input exceeds temp storage quota ({request.Limits.TempStorageQuotaMb} MB)."),
        []), jsonOptions);
    return 0;
}

try
{
    await using var stream = File.OpenRead(request.InputFilePath);
    var parserName = request.Format.ParserName;

    var readyFile = Environment.GetEnvironmentVariable("HEMOU_PARSEWORKER_TEST_READY_FILE");
    if (!string.IsNullOrWhiteSpace(readyFile))
    {
        await File.WriteAllTextAsync(readyFile, "parsing");
    }

    var hangMsRaw = Environment.GetEnvironmentVariable("HEMOU_PARSEWORKER_TEST_HANG_MS");
    if (int.TryParse(hangMsRaw, out var hangMs) && hangMs > 0)
    {
        await Task.Delay(hangMs);
    }

    ParseWorkerResponse response;
    if (string.Equals(parserName, "Docx", StringComparison.OrdinalIgnoreCase))
    {
        var outcome = new DocxParser().Parse(stream, request.FileName, request.Limits);
        response = new ParseWorkerResponse(outcome, []);
    }
    else if (string.Equals(parserName, "Xlsx", StringComparison.OrdinalIgnoreCase))
    {
        var outcome = new XlsxParser().Parse(stream, request.FileName, request.Limits);
        response = new ParseWorkerResponse(outcome, []);
    }
    else if (string.Equals(parserName, "Pptx", StringComparison.OrdinalIgnoreCase))
    {
        var outcome = new PptxParser().Parse(stream, request.FileName, request.Limits);
        response = new ParseWorkerResponse(outcome, []);
    }
    else if (string.Equals(parserName, "DelimitedText", StringComparison.OrdinalIgnoreCase))
    {
        var outcome = new DelimitedTextParser().Parse(stream, request.FileName, request.Limits);
        response = new ParseWorkerResponse(outcome, []);
    }
    else if (string.Equals(parserName, "StructuredData", StringComparison.OrdinalIgnoreCase))
    {
        var outcome = new StructuredDataParser().Parse(stream, request.FileName, request.Limits);
        response = new ParseWorkerResponse(outcome, []);
    }
    else if (string.Equals(parserName, "Html", StringComparison.OrdinalIgnoreCase))
    {
        var outcome = await new HtmlParser().ParseAsync(stream, request.FileName, request.Limits);
        response = new ParseWorkerResponse(outcome, []);
    }
    else if (string.Equals(parserName, "Email", StringComparison.OrdinalIgnoreCase))
    {
        response = await new EmailParser(new HtmlParser()).ParseAsync(
            stream, request.FileName, request.Limits, CancellationToken.None,
            request.Depth, request.CumulativeEntryCount, request.CumulativeUncompressedBytes);
    }
    else if (string.Equals(parserName, "ZipArchive", StringComparison.OrdinalIgnoreCase))
    {
        response = new ZipArchiveHandler().Extract(
            stream, request.FileName, request.Limits,
            request.Depth, request.CumulativeEntryCount, request.CumulativeUncompressedBytes);
    }
    else
    {
        response = new ParseWorkerResponse(
            ParseOutcome.Failed($"Unsupported worker parser '{parserName}'."),
            []);
    }

    await WriteResponseAsync(response, jsonOptions);
    return 0;
}
catch (Exception ex)
{
    await WriteResponseAsync(
        new ParseWorkerResponse(ParseOutcome.Failed($"Worker parse error: {ex.Message}"), []),
        jsonOptions);
    return 0;
}

static async Task WriteResponseAsync(ParseWorkerResponse response, JsonSerializerOptions options)
{
    var json = JsonSerializer.Serialize(response, options);
    await Console.Out.WriteAsync(json);
    await Console.Out.FlushAsync();
}

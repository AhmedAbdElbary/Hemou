using Hemou.Domain.Knowledge.Formats;

namespace Hemou.Application.Knowledge.Parsing;

public sealed record ParseWorkerRequest(
    string FileName,
    FormatDefinition Format,
    string InputFilePath,
    WorkerLimits Limits,
    int Depth = 0);

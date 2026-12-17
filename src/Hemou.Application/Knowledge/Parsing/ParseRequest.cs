using Hemou.Domain.Knowledge.Formats;

namespace Hemou.Application.Knowledge.Parsing;

public sealed record ParseRequest(string FileName, FormatDefinition Format);

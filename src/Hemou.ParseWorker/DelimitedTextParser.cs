using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.ParseWorker;

public sealed class DelimitedTextParser
{
    public ParseOutcome Parse(Stream content, string fileName, WorkerLimits limits)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(limits);

        var delimiter = Path.GetExtension(fileName).Equals(".tsv", StringComparison.OrdinalIgnoreCase)
            ? "\t"
            : ",";

        try
        {
            using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            var config = new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                Delimiter = delimiter,
                HasHeaderRecord = true,
                BadDataFound = null,
                MissingFieldFound = null
            };

            using var csv = new CsvParser(reader, config);
            string[]? headers = null;
            var blocks = new List<ParsedBlock>();
            var warnings = new List<string>();
            var sb = new StringBuilder();
            var rowCount = 0;

            while (csv.Read())
            {
                var record = csv.Record;
                if (record is null || record.Length == 0)
                    continue;

                var sanitized = record.Select(TextSanitizer.Sanitize).ToArray();
                if (sanitized.All(string.IsNullOrWhiteSpace))
                    continue;

                if (headers is null)
                {
                    headers = sanitized;
                    continue;
                }

                if (rowCount >= limits.MaxTableRows)
                {
                    warnings.Add($"Delimited rows truncated at MaxTableRows ({limits.MaxTableRows}).");
                    break;
                }

                rowCount++;
                var pairs = new List<string>(sanitized.Length);
                for (var i = 0; i < sanitized.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(sanitized[i]))
                        continue;

                    var header = i < headers.Length && !string.IsNullOrWhiteSpace(headers[i])
                        ? headers[i]
                        : $"Col{i + 1}";
                    pairs.Add($"{header}: {sanitized[i]}");
                }

                if (pairs.Count > 0)
                    sb.AppendLine(string.Join(" | ", pairs));
            }

            if (sb.Length > 0)
            {
                blocks.Add(new ParsedBlock(ParsedBlockKind.Table, sb.ToString().TrimEnd(), new BlockLocator()));
            }
            else if (headers is { Length: > 0 })
            {
                blocks.Add(new ParsedBlock(ParsedBlockKind.Table, string.Join(" | ", headers), new BlockLocator()));
            }

            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["title"] = Path.GetFileNameWithoutExtension(fileName)
            };

            return ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, warnings, [], 1));
        }
        catch (Exception ex) when (ex is CsvHelperException or IOException or DecoderFallbackException)
        {
            return ParseOutcome.Failed($"Malformed delimited file: {ex.Message}");
        }
    }
}

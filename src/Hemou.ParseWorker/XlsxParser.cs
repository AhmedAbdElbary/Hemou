using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.ParseWorker;

public sealed class XlsxParser
{
    public ParseOutcome Parse(Stream content, string fileName, WorkerLimits limits)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(limits);

        var (isValid, budgetError) = OfficeZipBudgetGuard.ValidateExpandedBudget(content, limits.MaxExpandedOfficeBytes);
        if (!isValid)
            return ParseOutcome.Failed(budgetError ?? "Office expanded byte budget exceeded.");

        try
        {
            using var doc = SpreadsheetDocument.Open(content, false);
            var workbookPart = doc.WorkbookPart;
            if (workbookPart?.Workbook?.Sheets is null)
                return ParseOutcome.Failed("XLSX workbook has no readable sheets.");

            var sharedStrings = workbookPart.SharedStringTablePart?.SharedStringTable;
            var blocks = new List<ParsedBlock>();
            var warnings = new List<string>();
            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var titleProp = TextSanitizer.Sanitize(doc.PackageProperties.Title);
            attributes["title"] = !string.IsNullOrWhiteSpace(titleProp)
                ? titleProp
                : Path.GetFileNameWithoutExtension(fileName);

            var totalCells = 0;
            var cellsTruncated = false;
            var sheetIndex = 0;

            foreach (var sheet in workbookPart.Workbook.Sheets.Elements<Sheet>())
            {
                if (cellsTruncated)
                    break;

                var relId = sheet.Id?.Value;
                if (string.IsNullOrWhiteSpace(relId))
                    continue;

                if (workbookPart.GetPartById(relId) is not WorksheetPart worksheetPart)
                    continue;

                sheetIndex++;
                var sheetName = TextSanitizer.Sanitize(sheet.Name?.Value);
                if (string.IsNullOrWhiteSpace(sheetName))
                    sheetName = $"Sheet{sheetIndex}";

                blocks.Add(new ParsedBlock(
                    ParsedBlockKind.Heading,
                    sheetName,
                    new BlockLocator(PageNumber: sheetIndex, SectionPath: sheetName)));

                var sheetData = worksheetPart.Worksheet?.GetFirstChild<SheetData>();
                if (sheetData is null)
                    continue;

                string[]? headers = null;
                var rowCount = 0;
                var tableSb = new StringBuilder();

                foreach (var row in sheetData.Elements<Row>())
                {
                    if (rowCount >= limits.MaxTableRows)
                    {
                        warnings.Add($"Sheet '{sheetName}' rows truncated at MaxTableRows ({limits.MaxTableRows}).");
                        break;
                    }

                    var cellValues = new List<string>();
                    foreach (var cell in row.Elements<Cell>())
                    {
                        if (totalCells >= limits.MaxSpreadsheetCells)
                        {
                            cellsTruncated = true;
                            warnings.Add($"Spreadsheet cells truncated at MaxSpreadsheetCells ({limits.MaxSpreadsheetCells}).");
                            break;
                        }

                        var value = ReadCellValue(cell, sharedStrings);
                        cellValues.Add(value);
                        totalCells++;
                    }

                    if (cellsTruncated)
                        break;

                    if (cellValues.Count == 0 || cellValues.All(string.IsNullOrWhiteSpace))
                        continue;

                    if (headers is null)
                    {
                        headers = cellValues.ToArray();
                        continue;
                    }

                    rowCount++;
                    var pairs = new List<string>(cellValues.Count);
                    for (var i = 0; i < cellValues.Count; i++)
                    {
                        var val = cellValues[i];
                        if (string.IsNullOrWhiteSpace(val))
                            continue;

                        var header = i < headers.Length && !string.IsNullOrWhiteSpace(headers[i])
                            ? headers[i]
                            : $"Col{i + 1}";
                        pairs.Add($"{header}: {val}");
                    }

                    if (pairs.Count > 0)
                        tableSb.AppendLine(string.Join(" | ", pairs));
                }

                if (tableSb.Length > 0)
                {
                    blocks.Add(new ParsedBlock(
                        ParsedBlockKind.Table,
                        tableSb.ToString().TrimEnd(),
                        new BlockLocator(PageNumber: sheetIndex, SectionPath: sheetName)));
                }
                else if (headers is { Length: > 0 } && headers.Any(h => !string.IsNullOrWhiteSpace(h)))
                {
                    blocks.Add(new ParsedBlock(
                        ParsedBlockKind.Table,
                        string.Join(" | ", headers.Where(h => !string.IsNullOrWhiteSpace(h))),
                        new BlockLocator(PageNumber: sheetIndex, SectionPath: sheetName)));
                }
            }

            return ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, warnings, [], Math.Max(1, sheetIndex)));
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or FormatException)
        {
            return ParseOutcome.Failed($"Malformed XLSX document: {ex.Message}");
        }
    }

    private static string ReadCellValue(Cell cell, SharedStringTable? sharedStrings)
    {
        var raw = cell.CellValue?.InnerText ?? cell.InnerText;
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        if (cell.DataType?.Value == CellValues.SharedString &&
            sharedStrings is not null &&
            int.TryParse(raw, out var index) &&
            index >= 0 &&
            index < sharedStrings.ChildElements.Count)
        {
            return TextSanitizer.Sanitize(sharedStrings.ChildElements[index].InnerText);
        }

        return TextSanitizer.Sanitize(raw);
    }
}

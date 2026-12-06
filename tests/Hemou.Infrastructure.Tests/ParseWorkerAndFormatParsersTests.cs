using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Presentation;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Wordprocessing;
using Hemou.Application.Knowledge.Formats;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Parsing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Hemou.Infrastructure.Tests;

public sealed class ParseWorkerAndFormatParsersTests
{
    [Fact]
    public async Task DocxParser_ExtractsHeadingsParagraphsAndTables_AndRejectsOfficeBomb()
    {
        var bytes = BuildSyntheticDocx("Pump Manual", "Section 1: Overview", "Centrifugal pump P-101.", ["Tag", "Flow"], ["P-101", "120 m3/h"]);
        var client = CreateClient();
        var format = CreateFormat("docx", "Docx", [".docx"]);

        await using var stream = new MemoryStream(bytes);
        var response = await client.ExtractAsync(stream, new ParseRequest("manual.docx", format));

        Assert.Equal(ParseStatus.Parsed, response.Outcome.Status);
        var doc = Assert.IsType<ParsedDocument>(response.Outcome.Document);
        Assert.Contains(doc.Blocks, b => b.Kind == ParsedBlockKind.Heading && b.Text.Contains("Section 1: Overview"));
        Assert.Contains(doc.Blocks, b => b.Kind == ParsedBlockKind.Paragraph && b.Text.Contains("Centrifugal pump P-101."));
        Assert.Contains(doc.Blocks, b => b.Kind == ParsedBlockKind.Table && b.Text.Contains("P-101 | 120 m3/h"));

        // Office XML expanded-bytes bomb test (MaxExpandedOfficeBytes = 2048)
        var tinyBudgetClient = CreateClient(new ParsingOptions { MaxExpandedOfficeBytes = 2048 });
        var bigText = new string('A', 20_000);
        var bombBytes = BuildSyntheticDocx("Bomb", "Heading", bigText, ["Col"], ["Val"]);
        await using var bombStream = new MemoryStream(bombBytes);
        var bombResponse = await tinyBudgetClient.ExtractAsync(bombStream, new ParseRequest("bomb.docx", format));

        Assert.Equal(ParseStatus.Failed, bombResponse.Outcome.Status);
        Assert.Contains("expanded byte budget", bombResponse.Outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task XlsxParser_ExtractsHeaderAwareRows()
    {
        var bytes = BuildSyntheticXlsx("Equipment", ["Tag", "Pressure"], ["V-201", "15 bar"]);
        var client = CreateClient();
        var format = CreateFormat("xlsx", "Xlsx", [".xlsx"]);

        await using var stream = new MemoryStream(bytes);
        var response = await client.ExtractAsync(stream, new ParseRequest("equip.xlsx", format));

        Assert.Equal(ParseStatus.Parsed, response.Outcome.Status);
        var doc = Assert.IsType<ParsedDocument>(response.Outcome.Document);
        Assert.Contains(doc.Blocks, b => b.Kind == ParsedBlockKind.Table && b.Text.Contains("Tag: V-201 | Pressure: 15 bar"));
    }

    [Fact]
    public async Task PptxParser_ExtractsSlideTextAndSpeakerNotes()
    {
        var bytes = BuildSyntheticPptx("Safety Briefing", "Wear PPE in Zone 2.");
        var client = CreateClient();
        var format = CreateFormat("pptx", "Pptx", [".pptx"]);

        await using var stream = new MemoryStream(bytes);
        var response = await client.ExtractAsync(stream, new ParseRequest("deck.pptx", format));

        Assert.Equal(ParseStatus.Parsed, response.Outcome.Status);
        var doc = Assert.IsType<ParsedDocument>(response.Outcome.Document);
        Assert.Contains(doc.Blocks, b => b.Text.Contains("Safety Briefing"));
        Assert.Contains(doc.Blocks, b => b.Text.Contains("[Speaker Notes]") && b.Text.Contains("Wear PPE in Zone 2."));
    }

    [Theory]
    [InlineData("data.csv", "Tag,Status\nP-101,Active\n")]
    [InlineData("data.tsv", "Tag\tStatus\nP-101\tActive\n")]
    public async Task DelimitedTextParser_ExtractsCsvAndTsv(string fileName, string content)
    {
        var client = CreateClient();
        var format = CreateFormat("delimited", "DelimitedText", [".csv", ".tsv"]);

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        var response = await client.ExtractAsync(stream, new ParseRequest(fileName, format));

        Assert.Equal(ParseStatus.Parsed, response.Outcome.Status);
        var doc = Assert.IsType<ParsedDocument>(response.Outcome.Document);
        Assert.Contains(doc.Blocks, b => b.Kind == ParsedBlockKind.Table && b.Text.Contains("Tag: P-101 | Status: Active"));
    }

    [Fact]
    public async Task StructuredDataParser_ParsesJsonYamlXml_AndProhibitsXmlDtd()
    {
        var client = CreateClient();
        var format = CreateFormat("structured", "StructuredData", [".json", ".yaml", ".xml"]);

        await using (var jsonStream = new MemoryStream(Encoding.UTF8.GetBytes("""{"pump":{"id":"P-101","flow":120}}""")))
        {
            var res = await client.ExtractAsync(jsonStream, new ParseRequest("config.json", format));
            Assert.Equal(ParseStatus.Parsed, res.Outcome.Status);
            Assert.Contains(res.Outcome.Document!.Blocks, b => b.Text.Contains("pump.id: P-101"));
        }

        await using (var yamlStream = new MemoryStream(Encoding.UTF8.GetBytes("pump:\n  id: P-202\n")))
        {
            var res = await client.ExtractAsync(yamlStream, new ParseRequest("config.yaml", format));
            Assert.Equal(ParseStatus.Parsed, res.Outcome.Status);
            Assert.Contains(res.Outcome.Document!.Blocks, b => b.Text.Contains("pump.id: P-202"));
        }

        await using (var xmlStream = new MemoryStream(Encoding.UTF8.GetBytes("<pump id=\"P-303\"><status>OK</status></pump>")))
        {
            var res = await client.ExtractAsync(xmlStream, new ParseRequest("config.xml", format));
            Assert.Equal(ParseStatus.Parsed, res.Outcome.Status);
            Assert.Contains(res.Outcome.Document!.Blocks, b => b.Text.Contains("pump.status: OK"));
        }

        const string xxe = """<?xml version="1.0"?><!DOCTYPE foo [<!ENTITY xxe SYSTEM "file:///etc/passwd">]><foo>&xxe;</foo>""";
        await using (var xxeStream = new MemoryStream(Encoding.UTF8.GetBytes(xxe)))
        {
            var res = await client.ExtractAsync(xxeStream, new ParseRequest("xxe.xml", format));
            Assert.Equal(ParseStatus.Failed, res.Outcome.Status);
        }
    }

    [Fact]
    public async Task HtmlParser_StripsScriptAndStyleElements()
    {
        const string html = """
            <html>
              <head><title>Valve Spec</title><style>body { color: red; }</style></head>
              <body>
                <script>alert('xss')</script>
                <h1>Main Valve</h1>
                <p>Rated for 25 bar.</p>
              </body>
            </html>
            """;
        var client = CreateClient();
        var format = CreateFormat("html", "Html", [".html"]);

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(html));
        var res = await client.ExtractAsync(stream, new ParseRequest("spec.html", format));

        Assert.True(res.Outcome.Status == ParseStatus.Parsed, res.Outcome.ErrorMessage);
        var allText = string.Join("\n", res.Outcome.Document!.Blocks.Select(b => b.Text));
        Assert.Contains("Main Valve", allText);
        Assert.Contains("Rated for 25 bar.", allText);
        Assert.DoesNotContain("alert('xss')", allText);
        Assert.DoesNotContain("color: red", allText);
    }

    [Fact]
    public async Task EmailParser_ExtractsEmlHeadersBodyAndAttachments()
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("Alice", "alice@example.com"));
        message.To.Add(new MailboxAddress("Bob", "bob@example.com"));
        message.Subject = "Pump Drawing Attached";

        var builder = new BodyBuilder { TextBody = "Please review the attached specification." };
        builder.Attachments.Add("notes.txt", Encoding.UTF8.GetBytes("Attachment body text"), ContentType.Parse("text/plain"));
        message.Body = builder.ToMessageBody();

        await using var emlStream = new MemoryStream();
        await message.WriteToAsync(emlStream);
        emlStream.Position = 0;

        var client = CreateClient();
        var format = CreateFormat("email", "Email", [".eml"]);
        var res = await client.ExtractAsync(emlStream, new ParseRequest("mail.eml", format));

        Assert.Equal(ParseStatus.Parsed, res.Outcome.Status);
        Assert.Contains(res.Outcome.Document!.Blocks, b => b.Text.Contains("Please review the attached specification."));
        var child = Assert.Single(res.Children);
        Assert.Equal("notes.txt", child.FileName);
        Assert.Equal("Attachment body text", Encoding.UTF8.GetString(Convert.FromBase64String(child.ContentBase64)));
    }

    [Fact]
    public void MsgFormat_IsUnsupportedInRegistry_SoStoredAtL0WithoutParsing()
    {
        var registry = new ConfiguredFormatRegistry(Options.Create(new FormatRegistryOptions
        {
            DefaultMaxBytes = 52_428_800,
            ParseTimeoutSeconds = 30,
            MaxPages = 500,
            SniffHeadBytes = 512,
            Rules =
            [
                new FormatRuleOptions
                {
                    Name = "email",
                    Extensions = [".eml"],
                    MimeTypes = ["message/rfc822", "text/plain"],
                    Enabled = true,
                    ParserName = "Email"
                }
            ]
        }));

        var msgDecision = registry.Resolve(".msg", "application/x-ole-storage", 1024);
        Assert.False(msgDecision.IsSupported);
        Assert.NotNull(msgDecision.Reason);

        var emlDecision = registry.Resolve(".eml", "message/rfc822", 1024);
        Assert.True(emlDecision.IsSupported);
    }

    [Fact]
    public async Task ParseWorker_RealProcessKillMidJob_ReturnsFailedAndHostKeepsServing()
    {
        var client = CreateClient(new ParsingOptions { WorkerTimeoutSeconds = 30 });
        var format = CreateFormat("structured", "StructuredData", [".json"]);

        await using var hangStream = new MemoryStream(Encoding.UTF8.GetBytes("""{"ok":true}"""));
        var killedResponse = await client.RunWorkerAsync(
            hangStream,
            new ParseRequest("hang.json", format),
            environmentOverrides: new Dictionary<string, string> { ["HEMOU_PARSEWORKER_TEST_HANG_MS"] = "30000" },
            onStarted: process => _ = Task.Run(async () =>
            {
                await Task.Delay(250);
                try { process.Kill(entireProcessTree: true); } catch { }
            }));

        Assert.Equal(ParseStatus.Failed, killedResponse.Outcome.Status);

        // Host process continues serving subsequent jobs cleanly
        await using var okStream = new MemoryStream(Encoding.UTF8.GetBytes("""{"recovered":true}"""));
        var okResponse = await client.ExtractAsync(okStream, new ParseRequest("ok.json", format));
        Assert.Equal(ParseStatus.Parsed, okResponse.Outcome.Status);
    }

    [Fact]
    public async Task ParseWorker_EnforcesWallClockTimeout_AndOptionsValidation()
    {
        var client = CreateClient(new ParsingOptions { WorkerTimeoutSeconds = 1 });
        var format = CreateFormat("structured", "StructuredData", [".json"]);

        await using var hangStream = new MemoryStream(Encoding.UTF8.GetBytes("""{"ok":true}"""));
        var timeoutResponse = await client.RunWorkerAsync(
            hangStream,
            new ParseRequest("slow.json", format),
            environmentOverrides: new Dictionary<string, string> { ["HEMOU_PARSEWORKER_TEST_HANG_MS"] = "15000" });

        Assert.Equal(ParseStatus.Failed, timeoutResponse.Outcome.Status);
        Assert.Contains("timed out", timeoutResponse.Outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        var validator = new ParsingOptionsValidator();
        Assert.True(validator.Validate(null, new ParsingOptions { WorkerMemoryMb = 16 }).Failed);
        Assert.True(validator.Validate(null, new ParsingOptions()).Succeeded);
    }

    [Fact]
    public async Task ParseWorker_JobObjectFailure_FailsClosedAndKillsWorker()
    {
        var client = new IsolatedParseWorkerClient(
            Options.Create(new ParsingOptions()),
            Options.Create(new ArchiveOptions()),
            Options.Create(new FormatRegistryOptions { DefaultMaxBytes = 52_428_800, ParseTimeoutSeconds = 30, MaxPages = 500, SniffHeadBytes = 512 }),
            NullLogger<IsolatedParseWorkerClient>.Instance,
            snapshotProvider: null,
            jobAssigner: (_, _, _) => null);

        var format = CreateFormat("structured", "StructuredData", [".json"]);
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("""{"ok":true}"""));
        var res = await client.ExtractAsync(stream, new ParseRequest("fail-closed.json", format));

        Assert.Equal(ParseStatus.Failed, res.Outcome.Status);
        Assert.Contains("resource limits", res.Outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    private static IsolatedParseWorkerClient CreateClient(ParsingOptions? parsingOptions = null) =>
        new(
            Options.Create(parsingOptions ?? new ParsingOptions()),
            Options.Create(new ArchiveOptions()),
            Options.Create(new FormatRegistryOptions
            {
                DefaultMaxBytes = 52_428_800,
                ParseTimeoutSeconds = 30,
                MaxPages = 500,
                SniffHeadBytes = 512
            }),
            NullLogger<IsolatedParseWorkerClient>.Instance);

    private static FormatDefinition CreateFormat(string name, string parserName, string[] extensions) =>
        new(name, extensions, ["application/octet-stream"], true, null, parserName);

    private static byte[] BuildSyntheticDocx(string title, string heading, string paragraph, string[] headers, string[] row)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document, true))
        {
            doc.PackageProperties.Title = title;
            var mainPart = doc.AddMainDocumentPart();
            mainPart.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(new Body());
            var body = mainPart.Document.Body!;

            body.AppendChild(new W.Paragraph(
                new W.ParagraphProperties(new ParagraphStyleId { Val = "Heading1" }),
                new W.Run(new W.Text(heading))));
            body.AppendChild(new W.Paragraph(new W.Run(new W.Text(paragraph))));

            var table = new W.Table();
            table.AppendChild(new W.TableRow(headers.Select(h => new W.TableCell(new W.Paragraph(new W.Run(new W.Text(h)))))));
            table.AppendChild(new W.TableRow(row.Select(c => new W.TableCell(new W.Paragraph(new W.Run(new W.Text(c)))))));
            body.AppendChild(table);
        }
        return ms.ToArray();
    }

    private static byte[] BuildSyntheticXlsx(string sheetName, string[] headers, string[] row)
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook, true))
        {
            var wbPart = doc.AddWorkbookPart();
            wbPart.Workbook = new Workbook();
            var wsPart = wbPart.AddNewPart<WorksheetPart>();
            var sheetData = new SheetData();
            wsPart.Worksheet = new Worksheet(sheetData);

            var sheets = wbPart.Workbook.AppendChild(new Sheets());
            sheets.AppendChild(new Sheet { Id = wbPart.GetIdOfPart(wsPart), SheetId = 1, Name = sheetName });

            sheetData.AppendChild(new Row(headers.Select(h => new Cell { DataType = CellValues.InlineString, InlineString = new InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text(h)) })));
            sheetData.AppendChild(new Row(row.Select(v => new Cell { DataType = CellValues.InlineString, InlineString = new InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text(v)) })));
        }
        return ms.ToArray();
    }

    private static byte[] BuildSyntheticPptx(string slideText, string notesText)
    {
        using var ms = new MemoryStream();
        using (var doc = PresentationDocument.Create(ms, PresentationDocumentType.Presentation, true))
        {
            var presPart = doc.AddPresentationPart();
            presPart.Presentation = new Presentation(new SlideIdList());

            var slidePart = presPart.AddNewPart<SlidePart>();
            slidePart.Slide = new Slide(
                new CommonSlideData(
                    new P.ShapeTree(
                        new P.NonVisualGroupShapeProperties(
                            new P.NonVisualDrawingProperties { Id = 1, Name = "" },
                            new P.NonVisualGroupShapeDrawingProperties(),
                            new ApplicationNonVisualDrawingProperties()),
                        new GroupShapeProperties(),
                        new P.Shape(
                            new P.TextBody(new A.BodyProperties(), new A.ListStyle(), new A.Paragraph(new A.Run(new A.Text(slideText))))))));

            var notesPart = slidePart.AddNewPart<NotesSlidePart>();
            notesPart.NotesSlide = new NotesSlide(
                new CommonSlideData(
                    new P.ShapeTree(
                        new P.NonVisualGroupShapeProperties(
                            new P.NonVisualDrawingProperties { Id = 1, Name = "" },
                            new P.NonVisualGroupShapeDrawingProperties(),
                            new ApplicationNonVisualDrawingProperties()),
                        new GroupShapeProperties(),
                        new P.Shape(
                            new P.TextBody(new A.BodyProperties(), new A.ListStyle(), new A.Paragraph(new A.Run(new A.Text(notesText))))))));

            presPart.Presentation.SlideIdList!.AppendChild(new SlideId
            {
                Id = 256,
                RelationshipId = presPart.GetIdOfPart(slidePart)
            });
        }
        return ms.ToArray();
    }
}

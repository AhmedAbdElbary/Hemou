using System.Text;
using Hemou.Application.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Formats;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class FormatRegistryAndSnifferTests
{
    private static FormatRegistryOptions DefaultOptions() => new()
    {
        DefaultMaxBytes = 1024,
        ParseTimeoutSeconds = 30,
        MaxPages = 100,
        SniffHeadBytes = 512,
        DeniedExtensions = [".exe", ".dll", ".bat", ".cmd", ".ps1", ".sh", ".msi"],
        DeniedMimeTypes = ["application/x-msdownload", "application/x-executable", "application/x-elf"],
        Rules =
        [
            new FormatRuleOptions
            {
                Name = "pdf",
                Extensions = [".pdf"],
                MimeTypes = ["application/pdf"],
                Enabled = true,
                ParserName = "PdfPig"
            },
            new FormatRuleOptions
            {
                Name = "markdown",
                Extensions = [".md", ".markdown"],
                MimeTypes = ["text/markdown", "text/plain"],
                Enabled = true,
                ParserName = "Markdig"
            },
            new FormatRuleOptions
            {
                Name = "text",
                Extensions = [".txt"],
                MimeTypes = ["text/plain"],
                Enabled = true,
                ParserName = "PlainText"
            },
            new FormatRuleOptions
            {
                Name = "docx",
                Extensions = [".docx"],
                MimeTypes = ["application/zip"],
                Enabled = false,
                ParserName = "Docx"
            }
        ]
    };

    [Fact]
    public async Task Sniffer_PdfExtensionWithZipBytes_DetectsZipAndReturnsMismatchWarning()
    {
        var sniffer = CreateSniffer();
        await using var stream = new MemoryStream([0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);

        var result = await sniffer.SniffAsync(stream, "spoofed.pdf");

        Assert.Equal("application/zip", result.DetectedMimeType);
        Assert.Equal(".pdf", result.DeclaredExtension);
        Assert.True(result.IsMismatch);
        Assert.NotNull(result.Warning);
    }

    [Fact]
    public async Task SnifferAndRegistry_PdfExtensionWithMzExecutableBytes_IsDenied()
    {
        var sniffer = CreateSniffer();
        var registry = CreateRegistry();
        await using var stream = new MemoryStream([0x4D, 0x5A, 0x90, 0x00]);

        var sniff = await sniffer.SniffAsync(stream, "malware.pdf");
        var decision = registry.Resolve(sniff.DeclaredExtension, sniff.DetectedMimeType, stream.Length);

        Assert.Equal("application/x-msdownload", sniff.DetectedMimeType);
        Assert.True(sniff.IsMismatch);
        Assert.False(decision.IsSupported);
        Assert.Equal(UnsupportedReason.Denied, decision.Reason);
    }

    [Fact]
    public void Registry_DisabledFormat_ReturnsUnsupportedDisabled()
    {
        var registry = CreateRegistry();

        var decision = registry.Resolve(".docx", "application/zip", 500);

        Assert.False(decision.IsSupported);
        Assert.Equal(UnsupportedReason.Disabled, decision.Reason);
    }

    [Fact]
    public void Registry_UnknownFormat_ReturnsUnsupportedUnknown()
    {
        var registry = CreateRegistry();

        var decision = registry.Resolve(".dwg", "application/octet-stream", 500);

        Assert.False(decision.IsSupported);
        Assert.Equal(UnsupportedReason.Unknown, decision.Reason);
    }

    [Fact]
    public void Registry_OversizeFile_ReturnsUnsupportedTooLarge()
    {
        var registry = CreateRegistry();

        var decision = registry.Resolve(".pdf", "application/pdf", 2048);

        Assert.False(decision.IsSupported);
        Assert.Equal(UnsupportedReason.TooLarge, decision.Reason);
    }

    [Fact]
    public async Task SnifferAndRegistry_ValidPdfMarkdownAndText_ReturnSupported()
    {
        var sniffer = CreateSniffer();
        var registry = CreateRegistry();

        await using var pdfStream = new MemoryStream("%PDF-1.7\n"u8.ToArray());
        var pdfSniff = await sniffer.SniffAsync(pdfStream, "spec.pdf");
        var pdfDecision = registry.Resolve(pdfSniff.DeclaredExtension, pdfSniff.DetectedMimeType, pdfStream.Length);
        Assert.True(pdfDecision.IsSupported);
        Assert.Equal("PdfPig", pdfDecision.Definition?.ParserName);

        await using var mdStream = new MemoryStream(Encoding.UTF8.GetBytes("# Heading\nBody"));
        var mdSniff = await sniffer.SniffAsync(mdStream, "readme.md");
        var mdDecision = registry.Resolve(mdSniff.DeclaredExtension, mdSniff.DetectedMimeType, mdStream.Length);
        Assert.True(mdDecision.IsSupported);
        Assert.Equal("Markdig", mdDecision.Definition?.ParserName);

        await using var txtStream = new MemoryStream(Encoding.UTF8.GetBytes("Plain notes"));
        var txtSniff = await sniffer.SniffAsync(txtStream, "notes.txt");
        var txtDecision = registry.Resolve(txtSniff.DeclaredExtension, txtSniff.DetectedMimeType, txtStream.Length);
        Assert.True(txtDecision.IsSupported);
        Assert.Equal("PlainText", txtDecision.Definition?.ParserName);
    }

    [Fact]
    public void FormatRegistryOptions_InvalidDefaultMaxBytes_FailsValidation()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Formats:DefaultMaxBytes"] = "0",
                ["Hemou:Formats:ParseTimeoutSeconds"] = "30",
                ["Hemou:Formats:MaxPages"] = "100",
                ["Hemou:Formats:SniffHeadBytes"] = "512"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddHemouKnowledgeFormats(config);
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<FormatRegistryOptions>>().Value);
    }

    private static MagicByteContentSniffer CreateSniffer() =>
        new(Options.Create(DefaultOptions()), NullLogger<MagicByteContentSniffer>.Instance);

    private static ConfiguredFormatRegistry CreateRegistry() =>
        new(Options.Create(DefaultOptions()));
}

using Hemou.Application.Knowledge.Intelligence;
using Hemou.Infrastructure.Knowledge.Intelligence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class DocumentTypeRegistryTests
{
    [Fact]
    public void DefaultAppSettingsConfig_ValidatesAndExposesTypesTemplatesAndPiiFlags()
    {
        var appSettingsPath = LocateApiAppSettings();
        var config = new ConfigurationBuilder()
            .AddJsonFile(appSettingsPath, optional: false)
            .Build();

        var services = new ServiceCollection();
        services.AddHemouKnowledgeIntelligence(config);
        using var provider = services.BuildServiceProvider();

        var registry = provider.GetRequiredService<IDocumentTypeRegistry>();
        Assert.Equal(0.70, registry.DefaultConfidenceThreshold);

        var drawing = registry.FindType("Drawing");
        Assert.NotNull(drawing);
        Assert.Equal("DrawingCard", drawing.ChunkingStrategy);
        Assert.Equal(2, registry.GetTemplatesForType("Drawing").Count);

        var drawnBy = drawing.FieldSchemas.Single(f => f.Name == "drawn_by");
        var checkedBy = drawing.FieldSchemas.Single(f => f.Name == "checked_by");
        var approvedBy = drawing.FieldSchemas.Single(f => f.Name == "approved_by");
        var dwgNo = drawing.FieldSchemas.Single(f => f.Name == "drawing_number");
        Assert.True(drawnBy.IsPersonalData);
        Assert.True(checkedBy.IsPersonalData);
        Assert.True(approvedBy.IsPersonalData);
        Assert.False(dwgNo.IsPersonalData);

        var cert = registry.FindType("Certificate");
        Assert.NotNull(cert);
        Assert.True(cert.FieldSchemas.Single(f => f.Name == "inspector_name").IsPersonalData);
        Assert.False(cert.FieldSchemas.Single(f => f.Name == "certificate_number").IsPersonalData);

        Assert.NotNull(registry.FindType("TechnicalSpecification"));
        Assert.NotNull(registry.FindType("Generic"));
    }

    [Fact]
    public void AddingDatasheetTypeViaConfigOnly_IsRecognizedWithoutCodeChanges()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:DocumentIntelligence:ConfidenceThreshold"] = "0.75",
                ["Hemou:DocumentIntelligence:Types:0:Name"] = "Datasheet",
                ["Hemou:DocumentIntelligence:Types:0:DisplayLabel"] = "Equipment Datasheet",
                ["Hemou:DocumentIntelligence:Types:0:ChunkingStrategy"] = "Generic",
                ["Hemou:DocumentIntelligence:Types:0:ClassifierRules:0:Kind"] = "TextContains",
                ["Hemou:DocumentIntelligence:Types:0:ClassifierRules:0:Pattern"] = "EQUIPMENT DATASHEET",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:Name"] = "tag_number",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:DataType"] = "Identifier",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:Required"] = "true",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:ValidatorKey"] = "non_empty"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddHemouKnowledgeIntelligence(config);
        using var provider = services.BuildServiceProvider();

        var registry = provider.GetRequiredService<IDocumentTypeRegistry>();
        var datasheet = registry.FindType("Datasheet");

        Assert.NotNull(datasheet);
        Assert.Equal("Equipment Datasheet", datasheet.DisplayLabel);
        Assert.Single(datasheet.FieldSchemas);
        Assert.Equal("tag_number", datasheet.FieldSchemas[0].Name);
    }

    [Theory]
    [MemberData(nameof(InvalidSchemaCases))]
    public void InvalidSchema_FailsOptionsValidation(Dictionary<string, string?> settings, string expectedMessageFragment)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var services = new ServiceCollection();
        services.AddHemouKnowledgeIntelligence(config);
        using var provider = services.BuildServiceProvider();

        var ex = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<DocumentTypeRegistryOptions>>().Value);

        Assert.Contains(expectedMessageFragment, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InvalidSchema_FailsValidateOnStart()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:DocumentIntelligence:Types:0:Name"] = "Drawing",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:Name"] = "revision",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:ValidatorKey"] = "bad_validator"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddHemouKnowledgeIntelligence(config);
        await using var provider = services.BuildServiceProvider();

        var startupValidator = provider.GetRequiredService<IAsyncStartupValidator>();
        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => startupValidator.ValidateAsync());
        Assert.Contains("unknown ValidatorKey", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    public static IEnumerable<object[]> InvalidSchemaCases()
    {
        yield return
        [
            new Dictionary<string, string?>
            {
                ["Hemou:DocumentIntelligence:Types:0:Name"] = "Drawing",
                ["Hemou:DocumentIntelligence:Types:1:Name"] = "drawing"
            },
            "Duplicate document type Name"
        ];

        yield return
        [
            new Dictionary<string, string?>
            {
                ["Hemou:DocumentIntelligence:Types:0:Name"] = "Drawing",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:Name"] = "revision",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:1:Name"] = "REVISION"
            },
            "duplicate field Name"
        ];

        yield return
        [
            new Dictionary<string, string?>
            {
                ["Hemou:DocumentIntelligence:Types:0:Name"] = "Drawing",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:Name"] = "revision",
                ["Hemou:DocumentIntelligence:Types:0:FieldSchemas:0:ValidatorKey"] = "unknown_validator"
            },
            "unknown ValidatorKey"
        ];

        yield return
        [
            new Dictionary<string, string?>
            {
                ["Hemou:DocumentIntelligence:TitleBlockTemplates:0:Id"] = "tpl-1",
                ["Hemou:DocumentIntelligence:TitleBlockTemplates:0:Zones:0:FieldName"] = "revision",
                ["Hemou:DocumentIntelligence:TitleBlockTemplates:0:Zones:0:NormalizedLeft"] = "0.5",
                ["Hemou:DocumentIntelligence:TitleBlockTemplates:0:Zones:0:NormalizedBottom"] = "0.1",
                ["Hemou:DocumentIntelligence:TitleBlockTemplates:0:Zones:0:NormalizedRight"] = "1.2",
                ["Hemou:DocumentIntelligence:TitleBlockTemplates:0:Zones:0:NormalizedTop"] = "0.5"
            },
            "within [0, 1]"
        ];

        yield return
        [
            new Dictionary<string, string?>
            {
                ["Hemou:DocumentIntelligence:Types:0:Name"] = "Drawing",
                ["Hemou:DocumentIntelligence:Types:0:TitleBlockTemplateRefs:0"] = "missing-template"
            },
            "unknown TitleBlockTemplate"
        ];
    }

    private static string LocateApiAppSettings()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Hemou.Api", "appsettings.json");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate src/Hemou.Api/appsettings.json.");
    }
}

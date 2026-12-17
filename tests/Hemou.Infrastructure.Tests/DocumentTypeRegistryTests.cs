using Hemou.Application.Admin;
using Hemou.Application.Admin.Commands;
using Hemou.Application.Common;
using Hemou.Application.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Intelligence;
using Hemou.Infrastructure.Knowledge.Extraction;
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

    [Fact]
    public void LoadingAdminSnapshot_RetainsBaselineNormalizersAndValidatorKeys_WhenOverrideOmitsThem()
    {
        var appSettingsPath = LocateApiAppSettings();
        var config = new ConfigurationBuilder()
            .AddJsonFile(appSettingsPath, optional: false)
            .Build();

        var options = new DocumentTypeRegistryOptions();
        config.GetSection(DocumentTypeRegistryOptions.SectionName).Bind(options);

        var drawingBaseline = options.Types.Single(t => t.Name == "Drawing");
        var snapshotProvider = new StaticSnapshotProvider(new AdminConfigurationSnapshot(
            Version: 1,
            Sources: [],
            Formats: [],
            DocumentTypes:
            [
                new AdminDocumentTypeDto(
                    "Drawing",
                    "Engineering Drawing Override",
                    drawingBaseline.ClassifierRules.Select(r => new AdminClassifierRuleDto(r.Pattern, r.Weight)).ToArray(),
                    drawingBaseline.FieldSchemas.Select(f => new AdminFieldSchemaDto(
                        f.Name,
                        f.DataType.ToString(),
                        f.Required,
                        ValidationRegex: null,
                        f.IsPersonalData,
                        NormalizerKey: null,
                        ValidatorKey: null)).ToArray())
            ],
            Templates: [],
            Settings: null));

        var registry = new ConfiguredDocumentTypeRegistry(Options.Create(options), snapshotProvider);
        var drawing = registry.FindType("Drawing");
        Assert.NotNull(drawing);

        var fieldsByName = drawing.FieldSchemas.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("trim_upper", fieldsByName["drawing_number"].NormalizerKey);
        Assert.Equal("drawing_number", fieldsByName["drawing_number"].ValidatorKey);
        Assert.Equal("iso_date", fieldsByName["issue_date"].NormalizerKey);
        Assert.Equal("date", fieldsByName["issue_date"].ValidatorKey);
        Assert.Equal("scale", fieldsByName["scale"].NormalizerKey);
        Assert.Equal("scale", fieldsByName["scale"].ValidatorKey);
        Assert.Equal("sheet", fieldsByName["sheet"].NormalizerKey);
        Assert.Equal("sheet", fieldsByName["sheet"].ValidatorKey);

        var validator = new FieldValidatorRegistry();
        var (scaleValid, scaleNorm) = validator.ValidateAndNormalize(
            "1 : 50",
            fieldsByName["scale"].ValidatorKey,
            fieldsByName["scale"].NormalizerKey,
            fieldsByName["scale"].ValidationRegex);
        Assert.True(scaleValid);
        Assert.Equal("1:50", scaleNorm);

        var (dateValid, dateNorm) = validator.ValidateAndNormalize(
            "15/06/2026",
            fieldsByName["issue_date"].ValidatorKey,
            fieldsByName["issue_date"].NormalizerKey,
            fieldsByName["issue_date"].ValidationRegex);
        Assert.True(dateValid);
        Assert.Equal("2026-06-15", dateNorm);
    }

    [Fact]
    public async Task CustomValidationRegex_FromAdminUpsert_AcceptsMatchesRejectsMismatchesAndHandlesInvalidOrSlowRegexSafely()
    {
        var repo = new InMemoryDocTypeRepository();
        var snapshotProvider = new StaticSnapshotProvider(new AdminConfigurationSnapshot(0, [], [], [], [], null));
        var handler = new UpsertAdminDocumentTypeHandler(
            repo,
            snapshotProvider,
            new NoOpUnitOfWork(),
            new NoOpOutbox());

        var customDto = new AdminDocumentTypeDto(
            "CustomTagSheet",
            "Custom equipment tag sheet",
            [new AdminClassifierRuleDto("TAG-SHEET", 1.0)],
            [new AdminFieldSchemaDto("tag_code", "String", true, "^[A-Z]+$", false, NormalizerKey: "trim_upper")]);

        var upsertResult = await handler.Handle(
            new UpsertAdminDocumentTypeCommand("CustomTagSheet", customDto, "user:admin"),
            CancellationToken.None);
        Assert.True(upsertResult.IsSuccess);
        Assert.Equal("trim_upper", upsertResult.Value.Fields[0].NormalizerKey);
        Assert.Equal("^[A-Z]+$", upsertResult.Value.Fields[0].ValidationRegex);

        snapshotProvider.Set(new AdminConfigurationSnapshot(1, [], [], [upsertResult.Value], [], null));
        var registry = new ConfiguredDocumentTypeRegistry(Options.Create(new DocumentTypeRegistryOptions()), snapshotProvider);
        var resolved = registry.FindType("CustomTagSheet");
        Assert.NotNull(resolved);

        var field = Assert.Single(resolved.FieldSchemas);
        Assert.Null(field.ValidatorKey);
        Assert.Equal("^[A-Z]+$", field.ValidationRegex);
        Assert.Equal("trim_upper", field.NormalizerKey);

        var validator = new FieldValidatorRegistry();
        var (accepted, acceptedNorm) = validator.ValidateAndNormalize("ABC", field.ValidatorKey, field.NormalizerKey, field.ValidationRegex);
        Assert.True(accepted);
        Assert.Equal("ABC", acceptedNorm);

        var (rejected, _) = validator.ValidateAndNormalize("abc123", field.ValidatorKey, field.NormalizerKey, field.ValidationRegex);
        Assert.False(rejected);

        // Invalid syntax and pathological backtracking must fail validation cleanly without throwing.
        var (invalidSyntaxOk, _) = validator.ValidateAndNormalize("ABC", null, null, "[unclosed");
        Assert.False(invalidSyntaxOk);

        var (timedOutOk, _) = validator.ValidateAndNormalize(new string('a', 35) + "!", null, null, "^(a+)+$");
        Assert.False(timedOutOk);

        // Handler rejects invalid regex syntax on save.
        var badUpsert = await handler.Handle(
            new UpsertAdminDocumentTypeCommand(
                "BadType",
                new AdminDocumentTypeDto("BadType", "bad", [], [new AdminFieldSchemaDto("code", "String", false, "[unclosed", false)]),
                "user:admin"),
            CancellationToken.None);
        Assert.True(badUpsert.IsFailure);
        Assert.Equal("admin.invalid_regex", badUpsert.Error.Code);

        // Handler rejects unknown ValidatorKey and unknown NormalizerKey on save.
        var badValidatorUpsert = await handler.Handle(
            new UpsertAdminDocumentTypeCommand(
                "BadValidatorType",
                new AdminDocumentTypeDto("BadValidatorType", "bad", [], [new AdminFieldSchemaDto("code", "String", false, null, false, ValidatorKey: "not_a_validator")]),
                "user:admin"),
            CancellationToken.None);
        Assert.True(badValidatorUpsert.IsFailure);
        Assert.Equal("admin.invalid_field_schema", badValidatorUpsert.Error.Code);

        var badNormalizerUpsert = await handler.Handle(
            new UpsertAdminDocumentTypeCommand(
                "BadNormalizerType",
                new AdminDocumentTypeDto("BadNormalizerType", "bad", [], [new AdminFieldSchemaDto("code", "String", false, null, false, NormalizerKey: "not_a_normalizer")]),
                "user:admin"),
            CancellationToken.None);
        Assert.True(badNormalizerUpsert.IsFailure);
        Assert.Equal("admin.invalid_field_schema", badNormalizerUpsert.Error.Code);

        // 256/257-character boundary tests including whitespace-only patterns.
        var maxLenOk = await handler.Handle(
            new UpsertAdminDocumentTypeCommand(
                "MaxLenType",
                new AdminDocumentTypeDto("MaxLenType", "max", [], [new AdminFieldSchemaDto("code", "String", false, new string('a', 256), false)]),
                "user:admin"),
            CancellationToken.None);
        Assert.True(maxLenOk.IsSuccess);

        var overLenFail = await handler.Handle(
            new UpsertAdminDocumentTypeCommand(
                "OverLenType",
                new AdminDocumentTypeDto("OverLenType", "over", [], [new AdminFieldSchemaDto("code", "String", false, new string('a', 257), false)]),
                "user:admin"),
            CancellationToken.None);
        Assert.True(overLenFail.IsFailure);
        Assert.Equal("admin.invalid_regex", overLenFail.Error.Code);

        var maxWhitespaceOk = await handler.Handle(
            new UpsertAdminDocumentTypeCommand(
                "MaxWsType",
                new AdminDocumentTypeDto("MaxWsType", "maxws", [], [new AdminFieldSchemaDto("code", "String", false, new string(' ', 256), false)]),
                "user:admin"),
            CancellationToken.None);
        Assert.True(maxWhitespaceOk.IsSuccess);

        var overWhitespaceFail = await handler.Handle(
            new UpsertAdminDocumentTypeCommand(
                "OverWsType",
                new AdminDocumentTypeDto("OverWsType", "overws", [], [new AdminFieldSchemaDto("code", "String", false, new string(' ', 257), false)]),
                "user:admin"),
            CancellationToken.None);
        Assert.True(overWhitespaceFail.IsFailure);
        Assert.Equal("admin.invalid_regex", overWhitespaceFail.Error.Code);
    }

    [Fact]
    public async Task WhitespaceOnlyAndLiteralNoneRegexes_ArePreservedAndEnforcedAcrossSaveAndReload()
    {
        var repo = new InMemoryDocTypeRepository();
        var snapshotProvider = new StaticSnapshotProvider(new AdminConfigurationSnapshot(0, [], [], [], [], null));
        var handler = new UpsertAdminDocumentTypeHandler(
            repo,
            snapshotProvider,
            new NoOpUnitOfWork(),
            new NoOpOutbox());

        var dto = new AdminDocumentTypeDto(
            "RegexSemantics",
            "Literal space, trailing space, and literal none regexes",
            [],
            [
                new AdminFieldSchemaDto("space_required", "String", false, ValidationRegex: " ", IsPersonalData: false),
                new AdminFieldSchemaDto("spaced_code", "String", false, ValidationRegex: "^ABC$|DEF ", IsPersonalData: false),
                new AdminFieldSchemaDto("literal_none", "String", false, ValidationRegex: "none", IsPersonalData: false, ValidatorKey: null)
            ]);

        var saved = await handler.Handle(
            new UpsertAdminDocumentTypeCommand("RegexSemantics", dto, "user:admin"),
            CancellationToken.None);
        Assert.True(saved.IsSuccess);

        snapshotProvider.Set(new AdminConfigurationSnapshot(1, [], [], [saved.Value], [], null));
        var registry = new ConfiguredDocumentTypeRegistry(Options.Create(new DocumentTypeRegistryOptions()), snapshotProvider);
        var resolved = registry.FindType("RegexSemantics");
        Assert.NotNull(resolved);

        var validator = new FieldValidatorRegistry();

        var spaceRequired = resolved.FieldSchemas.Single(f => f.Name == "space_required");
        Assert.Equal(" ", spaceRequired.ValidationRegex);
        Assert.False(validator.ValidateAndNormalize("ABCDEF", spaceRequired.ValidatorKey, spaceRequired.NormalizerKey, spaceRequired.ValidationRegex).IsValid);
        Assert.True(validator.ValidateAndNormalize("A B", spaceRequired.ValidatorKey, spaceRequired.NormalizerKey, spaceRequired.ValidationRegex).IsValid);

        var spacedCode = resolved.FieldSchemas.Single(f => f.Name == "spaced_code");
        Assert.Equal("^ABC$|DEF ", spacedCode.ValidationRegex);
        Assert.True(validator.ValidateAndNormalize("ABC", spacedCode.ValidatorKey, spacedCode.NormalizerKey, spacedCode.ValidationRegex).IsValid);
        Assert.False(validator.ValidateAndNormalize("DEF-999", spacedCode.ValidatorKey, spacedCode.NormalizerKey, spacedCode.ValidationRegex).IsValid);

        var literalNone = resolved.FieldSchemas.Single(f => f.Name == "literal_none");
        Assert.Null(literalNone.ValidatorKey);
        Assert.Equal("none", literalNone.ValidationRegex);
        Assert.False(validator.ValidateAndNormalize("ABC", literalNone.ValidatorKey, literalNone.NormalizerKey, literalNone.ValidationRegex).IsValid);
        Assert.True(validator.ValidateAndNormalize("none", literalNone.ValidatorKey, literalNone.NormalizerKey, literalNone.ValidationRegex).IsValid);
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

    private sealed class StaticSnapshotProvider(AdminConfigurationSnapshot initial) : IAdminConfigurationSnapshotProvider
    {
        public AdminConfigurationSnapshot Current { get; private set; } = initial;

        public void Set(AdminConfigurationSnapshot snapshot) => Current = snapshot;

        public Task RefreshAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class InMemoryDocTypeRepository : IAdminConfigurationRepository
    {
        public Task<(AdminDocumentTypeDto Dto, bool Changed)> UpsertDocumentTypeAsync(
            string name,
            AdminDocumentTypeDto dto,
            CancellationToken ct = default) =>
            Task.FromResult((dto with { Name = name }, true));

        public Task<(AdminSourceDto Dto, bool Changed)> UpsertSourceAsync(string name, AdminSourceDto dto, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(AdminJobDto? Job, int StatusCode, string? Error)> RetryJobAsync(Guid id, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(AdminFormatDto Dto, bool Changed)> UpsertFormatAsync(string name, AdminFormatDto dto, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(AdminTemplateDto Dto, bool Changed)> UpsertTemplateAsync(string id, AdminTemplateDto dto, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(AdminIndexProfileDto Dto, bool Changed)> UpsertIndexProfileAsync(string name, AdminIndexProfileDto dto, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(AdminAiProviderDto Dto, bool Changed)> UpsertAiProviderAsync(string id, AdminAiProviderUpsertRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(AdminSettingsDto Dto, bool Changed)> UpdateSettingsAsync(AdminSettingsDto dto, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(AdminIndexProfileDto? Dto, int StatusCode, string? Error)> BindIndexProfileProvidersAsync(
            string profileName,
            string? embeddingProviderId,
            string? extractionProviderId,
            string? ocrProviderId,
            CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(AdminSourceDto? Dto, int StatusCode, string? Error)> UpdateSourceExternalEgressAsync(
            string sourceName,
            bool allowExternalAiEgress,
            Hemou.Domain.Knowledge.DataClassification dataClassification,
            bool piiRedactionBeforeExternal,
            CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private sealed class NoOpUnitOfWork : IUnitOfWork
    {
        public Task BeginAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task CommitAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RollbackAsync(CancellationToken ct = default) => Task.CompletedTask;
        public IReadOnlyCollection<Hemou.SharedKernel.IDomainEvent> CollectAndClearDomainEvents() => [];
    }

    private sealed class NoOpOutbox : IIntegrationEventOutbox
    {
        public void Enqueue(IIntegrationEvent integrationEvent) { }
        public IReadOnlyList<IIntegrationEvent> Drain() => [];
        public Task PersistImmediateAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}

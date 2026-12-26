namespace Hemou.Application.Admin;

public sealed record AdminConfigurationSnapshot(
    long Version,
    IReadOnlyList<AdminSourceDto> Sources,
    IReadOnlyList<AdminFormatDto> Formats,
    IReadOnlyList<AdminDocumentTypeDto> DocumentTypes,
    IReadOnlyList<AdminTemplateDto> Templates,
    AdminSettingsDto? Settings,
    IReadOnlyList<AdminAiProviderDto>? AiProviders = null,
    IReadOnlyList<AdminIndexProfileDto>? IndexProfiles = null);

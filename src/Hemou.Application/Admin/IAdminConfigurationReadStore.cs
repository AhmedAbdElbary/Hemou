namespace Hemou.Application.Admin;

public interface IAdminConfigurationReadStore
{
    Task<IReadOnlyList<AdminSourceDto>> ListSourcesAsync(CancellationToken ct = default);
    Task<AdminJobsPageDto> ListJobsAsync(string? status, string? source, int limit, int offset, CancellationToken ct = default);
    Task<IReadOnlyList<AdminFormatDto>> ListFormatsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AdminDocumentTypeDto>> ListDocumentTypesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AdminTemplateDto>> ListTemplatesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AdminIndexProfileDto>> ListIndexProfilesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AdminAiProviderDto>> ListAiProvidersAsync(CancellationToken ct = default);
    Task<AdminSettingsDto> GetSettingsAsync(CancellationToken ct = default);
}

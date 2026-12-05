namespace Hemou.Application.Admin;

public interface IAdminConfigurationRepository
{
    Task<(AdminSourceDto Dto, bool Changed)> UpsertSourceAsync(string name, AdminSourceDto dto, CancellationToken ct = default);
    Task<(AdminJobDto? Job, int StatusCode, string? Error)> RetryJobAsync(Guid id, CancellationToken ct = default);
    Task<(AdminFormatDto Dto, bool Changed)> UpsertFormatAsync(string name, AdminFormatDto dto, CancellationToken ct = default);
    Task<(AdminDocumentTypeDto Dto, bool Changed)> UpsertDocumentTypeAsync(string name, AdminDocumentTypeDto dto, CancellationToken ct = default);
    Task<(AdminTemplateDto Dto, bool Changed)> UpsertTemplateAsync(string id, AdminTemplateDto dto, CancellationToken ct = default);
    Task<(AdminIndexProfileDto Dto, bool Changed)> UpsertIndexProfileAsync(string name, AdminIndexProfileDto dto, CancellationToken ct = default);
    Task<(AdminAiProviderDto Dto, bool Changed)> UpsertAiProviderAsync(string id, AdminAiProviderUpsertRequest req, CancellationToken ct = default);
    Task<(AdminSettingsDto Dto, bool Changed)> UpdateSettingsAsync(AdminSettingsDto dto, CancellationToken ct = default);
}

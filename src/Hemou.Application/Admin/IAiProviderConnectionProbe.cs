namespace Hemou.Application.Admin;

public interface IAiProviderConnectionProbe
{
    Task<AdminAiProviderTestConnectionResult> TestConnectionAsync(
        AdminAiProviderDto provider,
        CancellationToken cancellationToken = default);
}

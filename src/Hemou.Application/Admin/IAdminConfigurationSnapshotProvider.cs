namespace Hemou.Application.Admin;

public interface IAdminConfigurationSnapshotProvider
{
    AdminConfigurationSnapshot Current { get; }
    Task RefreshAsync(CancellationToken ct = default);
}

using Hemou.Application.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Admin;

public sealed class AdminConfigurationSnapshotProvider(
    IServiceScopeFactory scopeFactory,
    TimeProvider? timeProvider = null,
    TimeSpan? refreshInterval = null) : IAdminConfigurationSnapshotProvider
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly TimeSpan _refreshInterval = refreshInterval ?? TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private volatile AdminConfigurationSnapshot _snapshot = new(0, [], [], [], [], null);
    private long _lastRefreshTicks;

    public AdminConfigurationSnapshot Current
    {
        get
        {
            var lastTicks = Interlocked.Read(ref _lastRefreshTicks);
            if (lastTicks == 0 || _time.GetUtcNow().UtcTicks - lastTicks > _refreshInterval.Ticks)
            {
                // Best-effort synchronous refresh when stale for multi-instance safety
                TryRefreshSynchronously();
            }
            return _snapshot;
        }
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            using var scope = scopeFactory.CreateScope();
            var readStore = scope.ServiceProvider.GetRequiredService<IAdminConfigurationReadStore>();

            var sources = await readStore.ListSourcesAsync(ct);
            var formats = await readStore.ListFormatsAsync(ct);
            var docTypes = await readStore.ListDocumentTypesAsync(ct);
            var templates = await readStore.ListTemplatesAsync(ct);
            var settings = await readStore.GetSettingsAsync(ct);
            var aiProviders = await readStore.ListAiProvidersAsync(ct);
            var indexProfiles = await readStore.ListIndexProfilesAsync(ct);

            var nextVersion = _snapshot.Version + 1;
            _snapshot = new AdminConfigurationSnapshot(nextVersion, sources, formats, docTypes, templates, settings, aiProviders, indexProfiles);
            Interlocked.Exchange(ref _lastRefreshTicks, _time.GetUtcNow().UtcTicks);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private void TryRefreshSynchronously()
    {
        if (!_refreshLock.Wait(0))
            return;

        try
        {
            using var scope = scopeFactory.CreateScope();
            var readStore = scope.ServiceProvider.GetRequiredService<IAdminConfigurationReadStore>();

            var sources = readStore.ListSourcesAsync().GetAwaiter().GetResult();
            var formats = readStore.ListFormatsAsync().GetAwaiter().GetResult();
            var docTypes = readStore.ListDocumentTypesAsync().GetAwaiter().GetResult();
            var templates = readStore.ListTemplatesAsync().GetAwaiter().GetResult();
            var settings = readStore.GetSettingsAsync().GetAwaiter().GetResult();
            var aiProviders = readStore.ListAiProvidersAsync().GetAwaiter().GetResult();
            var indexProfiles = readStore.ListIndexProfilesAsync().GetAwaiter().GetResult();

            var nextVersion = _snapshot.Version + 1;
            _snapshot = new AdminConfigurationSnapshot(nextVersion, sources, formats, docTypes, templates, settings, aiProviders, indexProfiles);
            Interlocked.Exchange(ref _lastRefreshTicks, _time.GetUtcNow().UtcTicks);
        }
        catch
        {
            // Keep last known good snapshot if DB is not yet migrated/available at startup
            Interlocked.Exchange(ref _lastRefreshTicks, _time.GetUtcNow().UtcTicks);
        }
        finally
        {
            _refreshLock.Release();
        }
    }
}

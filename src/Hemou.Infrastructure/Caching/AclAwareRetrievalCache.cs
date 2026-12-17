using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Hemou.Application.Admin;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Deployment;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Caching;

public sealed class AclAwareRetrievalCache(
    IOptions<CachingOptions> options,
    TimeProvider? timeProvider = null,
    IAdminConfigurationSnapshotProvider? snapshotProvider = null,
    IOptions<RuntimeOptions>? runtimeOptions = null,
    IPostgresBackplaneState? backplaneState = null,
    IRetrievalCacheEpochStore? epochStore = null) : IRetrievalCache
{
    private const int MaxEntries = 2_000;
    private readonly ConcurrentDictionary<string, RetrievalCacheEntry> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _fifo = new();
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly object _epochLock = new();
    private long _localEpoch;
    private long _knownDbEpoch;

    public long CurrentEpoch
    {
        get
        {
            if (!IsEffectivelyActive())
                return Volatile.Read(ref _localEpoch);

            return TrySyncAuthoritativeEpoch(out var epoch) ? epoch : -1;
        }
    }

    public bool TryGet(
        string query,
        IReadOnlyCollection<string> callerPrincipals,
        string filterKey,
        string profileName,
        string embeddingModel,
        string indexVersion,
        out HybridSearchResult? result)
    {
        result = null;
        if (!IsEffectivelyActive() || callerPrincipals.Count == 0)
            return false;

        if (!TrySyncAuthoritativeEpoch(out var epoch))
            return false;

        var key = BuildKey(query, callerPrincipals, filterKey, profileName, embeddingModel, indexVersion, epoch);
        if (!_entries.TryGetValue(key, out var entry))
            return false;

        if (_time.GetUtcNow() >= entry.ExpiresAtUtc)
        {
            _entries.TryRemove(key, out _);
            return false;
        }

        result = entry.Result;
        return true;
    }

    public bool TrySet(
        string query,
        IReadOnlyCollection<string> callerPrincipals,
        string filterKey,
        string profileName,
        string embeddingModel,
        string indexVersion,
        long expectedEpoch,
        HybridSearchResult result)
    {
        if (expectedEpoch < 0 || !IsEffectivelyActive() || callerPrincipals.Count == 0)
            return false;

        var live = snapshotProvider?.Current.Settings;
        if (!TrySyncAuthoritativeEpoch(out var currentEpoch) || currentEpoch != expectedEpoch)
            return false;

        var ttlSeconds = live?.RetrievalCacheTtlSeconds ?? options.Value.RetrievalCacheTtlSeconds;
        var ttl = TimeSpan.FromSeconds(Math.Max(1, ttlSeconds));
        var key = BuildKey(query, callerPrincipals, filterKey, profileName, embeddingModel, indexVersion, expectedEpoch);

        lock (_epochLock)
        {
            var effectiveEpoch = epochStore is null
                ? Volatile.Read(ref _localEpoch)
                : CombineEpochs(_knownDbEpoch, Volatile.Read(ref _localEpoch));
            if (effectiveEpoch != expectedEpoch)
                return false;

            var entry = new RetrievalCacheEntry(result, _time.GetUtcNow().Add(ttl), _knownDbEpoch);
            if (_entries.TryAdd(key, entry))
            {
                _fifo.Enqueue(key);
                while (_entries.Count > MaxEntries && _fifo.TryDequeue(out var evictKey))
                    _entries.TryRemove(evictKey, out _);
            }
            else
            {
                _entries[key] = entry;
            }

            return true;
        }
    }

    public void InvalidateAll()
    {
        lock (_epochLock)
        {
            Interlocked.Increment(ref _localEpoch);
            _entries.Clear();
        }
    }

    public void InvalidateOlderThan(long dbEpoch)
    {
        if (dbEpoch <= 0)
        {
            InvalidateAll();
            return;
        }

        lock (_epochLock)
        {
            if (dbEpoch <= _knownDbEpoch)
                return;

            _knownDbEpoch = dbEpoch;
            foreach (var kv in _entries)
            {
                if (kv.Value.DbEpoch < dbEpoch)
                    _entries.TryRemove(kv.Key, out _);
            }
        }
    }

    private static long CombineEpochs(long dbEpoch, long localEpoch) =>
        unchecked((dbEpoch << 20) ^ localEpoch);

    private static string BuildKey(
        string query,
        IReadOnlyCollection<string> callerPrincipals,
        string filterKey,
        string profileName,
        string embeddingModel,
        string indexVersion,
        long epoch)
    {
        var sortedPrincipals = string.Join(",", callerPrincipals.OrderBy(p => p, StringComparer.Ordinal));
        var raw = $"{epoch}|{indexVersion}|{profileName}|{embeddingModel}|{sortedPrincipals}|{filterKey}|{query.Trim()}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    private bool IsEffectivelyActive()
    {
        if (runtimeOptions is not null && runtimeOptions.Value.Role != RuntimeRole.All)
            return false;

        if (backplaneState is { IsEnabled: true, IsConnected: false })
            return false;

        return snapshotProvider?.Current.Settings?.RetrievalCacheEnabled ?? options.Value.RetrievalCacheEnabled;
    }

    private bool TrySyncAuthoritativeEpoch(out long effectiveEpoch)
    {
        if (epochStore is null)
        {
            lock (_epochLock)
            {
                effectiveEpoch = Volatile.Read(ref _localEpoch);
                return true;
            }
        }

        var committedDbEpoch = epochStore.ReadCommittedEpoch();
        if (!committedDbEpoch.HasValue || committedDbEpoch.Value < 0)
        {
            effectiveEpoch = -1;
            return false;
        }

        lock (_epochLock)
        {
            if (committedDbEpoch.Value < _knownDbEpoch)
            {
                effectiveEpoch = -1;
                return false;
            }

            if (committedDbEpoch.Value > _knownDbEpoch)
            {
                _knownDbEpoch = committedDbEpoch.Value;
                _entries.Clear();
            }

            effectiveEpoch = CombineEpochs(_knownDbEpoch, Volatile.Read(ref _localEpoch));
            return true;
        }
    }
}

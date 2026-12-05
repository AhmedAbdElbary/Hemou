using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Hemou.Application.Admin;
using Hemou.Application.Retrieval.Contracts;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Caching;

public sealed class AclAwareRetrievalCache(
    IOptions<CachingOptions> options,
    TimeProvider? timeProvider = null,
    IAdminConfigurationSnapshotProvider? snapshotProvider = null) : IRetrievalCache
{
    private const int MaxEntries = 2_000;
    private readonly ConcurrentDictionary<string, CacheEntry> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _fifo = new();
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private long _aclEpoch;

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
        var enabled = snapshotProvider?.Current.Settings?.RetrievalCacheEnabled ?? options.Value.RetrievalCacheEnabled;
        if (!enabled || callerPrincipals.Count == 0)
            return false;

        var key = BuildKey(query, callerPrincipals, filterKey, profileName, embeddingModel, indexVersion, Interlocked.Read(ref _aclEpoch));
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

    public void Set(
        string query,
        IReadOnlyCollection<string> callerPrincipals,
        string filterKey,
        string profileName,
        string embeddingModel,
        string indexVersion,
        HybridSearchResult result)
    {
        var live = snapshotProvider?.Current.Settings;
        var enabled = live?.RetrievalCacheEnabled ?? options.Value.RetrievalCacheEnabled;
        if (!enabled || callerPrincipals.Count == 0)
            return;

        var ttlSeconds = live?.RetrievalCacheTtlSeconds ?? options.Value.RetrievalCacheTtlSeconds;
        var ttl = TimeSpan.FromSeconds(Math.Max(1, ttlSeconds));
        var key = BuildKey(query, callerPrincipals, filterKey, profileName, embeddingModel, indexVersion, Interlocked.Read(ref _aclEpoch));
        var entry = new CacheEntry(result, _time.GetUtcNow().Add(ttl));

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
    }

    public void InvalidateAll()
    {
        Interlocked.Increment(ref _aclEpoch);
        _entries.Clear();
    }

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

    private sealed record CacheEntry(HybridSearchResult Result, DateTimeOffset ExpiresAtUtc);
}

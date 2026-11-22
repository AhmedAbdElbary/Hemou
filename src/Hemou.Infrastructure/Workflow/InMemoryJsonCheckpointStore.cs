using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;

namespace Hemou.Infrastructure.Workflow;

internal sealed class InMemoryJsonCheckpointStore : ICheckpointStore<JsonElement>
{
    private readonly Dictionary<string, JsonElement> _checkpoints = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<CheckpointInfo>> _index = new(StringComparer.Ordinal);

    public CheckpointInfo? LatestCheckpointInfo { get; private set; }
    public JsonElement? LatestCheckpoint { get; private set; }

    public Dictionary<string, JsonElement> ExportCheckpoints() => new(_checkpoints, StringComparer.Ordinal);

    public Dictionary<string, List<CheckpointInfo>> ExportIndex() =>
        _index.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.Ordinal);

    public void ImportState(
        IReadOnlyDictionary<string, JsonElement> checkpoints,
        IReadOnlyDictionary<string, List<CheckpointInfo>> index)
    {
        _checkpoints.Clear();
        foreach (var kv in checkpoints)
            _checkpoints[kv.Key] = kv.Value.Clone();

        _index.Clear();
        foreach (var kv in index)
            _index[kv.Key] = kv.Value.ToList();
    }

    public void SeedCheckpoint(string runId, CheckpointInfo info, JsonElement value)
    {
        var key = $"{runId}:{info.CheckpointId}";
        _checkpoints[key] = value.Clone();
        if (!_index.TryGetValue(runId, out var list))
        {
            list = [];
            _index[runId] = list;
        }

        list.Add(info);
    }

    public ValueTask<CheckpointInfo> CreateCheckpointAsync(string runId, JsonElement value, CheckpointInfo? parent = null)
    {
        var info = new CheckpointInfo(runId, Guid.NewGuid().ToString("N"));
        var key = $"{runId}:{info.CheckpointId}";
        _checkpoints[key] = value.Clone();
        if (!_index.TryGetValue(runId, out var list))
        {
            list = [];
            _index[runId] = list;
        }

        list.Add(info);
        LatestCheckpointInfo = info;
        LatestCheckpoint = value.Clone();
        return ValueTask.FromResult(info);
    }

    public ValueTask<JsonElement> RetrieveCheckpointAsync(string runId, CheckpointInfo key)
    {
        var mapKey = $"{runId}:{key.CheckpointId}";
        return ValueTask.FromResult(_checkpoints.TryGetValue(mapKey, out var value) ? value : default);
    }

    public ValueTask<IEnumerable<CheckpointInfo>> RetrieveIndexAsync(string runId, CheckpointInfo? withParent = null)
    {
        IEnumerable<CheckpointInfo> items = _index.TryGetValue(runId, out var list) ? list : [];
        return ValueTask.FromResult(items);
    }
}

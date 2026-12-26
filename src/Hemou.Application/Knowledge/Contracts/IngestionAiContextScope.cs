namespace Hemou.Application.Knowledge.Contracts;

internal sealed class IngestionAiContextScope(
    AsyncLocal<IngestionAiContextData?> slot,
    IngestionAiContextData? previous) : IDisposable
{
    private bool _disposed;

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        slot.Value = previous;
    }
}

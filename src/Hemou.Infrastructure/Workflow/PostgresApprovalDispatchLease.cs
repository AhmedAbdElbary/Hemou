using System.Data;
using Hemou.Application.Workflow;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Hemou.Infrastructure.Workflow;

internal sealed class PostgresApprovalDispatchLease : IApprovalDispatchLease
{
    private readonly NpgsqlConnection _connection;
    private readonly long _lockKey;
    private readonly SemaphoreSlim _hostLeaseSlots;
    private readonly TimeSpan _heartbeatInterval;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private readonly CancellationTokenSource _leaseLostCts = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Task _heartbeatTask;
    private int _disposed;
    private int _leaseLost;

    public PostgresApprovalDispatchLease(
        NpgsqlConnection connection,
        long lockKey,
        SemaphoreSlim hostLeaseSlots,
        TimeSpan heartbeatInterval,
        ILogger logger)
    {
        _connection = connection;
        _lockKey = lockKey;
        _hostLeaseSlots = hostLeaseSlots;
        _heartbeatInterval = heartbeatInterval > TimeSpan.Zero ? heartbeatInterval : TimeSpan.FromSeconds(5);
        _logger = logger;

        _connection.StateChange += OnConnectionStateChange;
        if (_connection.State != ConnectionState.Open)
        {
            SignalLeaseLost($"Lock connection entered state {_connection.State} before monitoring started.");
            _heartbeatTask = Task.CompletedTask;
        }
        else
        {
            _heartbeatTask = Task.Run(HeartbeatLoopAsync, CancellationToken.None);
        }
    }

    public CancellationToken LeaseLostToken => _leaseLostCts.Token;

    public async Task<bool> VerifyStillHeldAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _leaseLost) != 0)
            return false;

        try
        {
            await _connectionGate.WaitAsync(cancellationToken);
        }
        catch (ObjectDisposedException)
        {
            return false;
        }

        try
        {
            if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _leaseLost) != 0)
                return false;

            if (_connection.State != ConnectionState.Open)
            {
                SignalLeaseLost($"Lock connection state is {_connection.State}.");
                return false;
            }

            await using var pingCmd = new NpgsqlCommand("SELECT 1;", _connection)
            {
                CommandTimeout = 5
            };
            await pingCmd.ExecuteScalarAsync(cancellationToken);
            return Volatile.Read(ref _leaseLost) == 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && Volatile.Read(ref _leaseLost) == 0)
        {
            throw;
        }
        catch (Exception ex)
        {
            SignalLeaseLost("Lock session verification query failed.", ex);
            return false;
        }
        finally
        {
            try
            {
                _connectionGate.Release();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _connection.StateChange -= OnConnectionStateChange;
        try
        {
            await _disposeCts.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            await _heartbeatTask;
        }
        catch
        {
        }

        await _connectionGate.WaitAsync(CancellationToken.None);
        try
        {
            if (_connection.State == ConnectionState.Open && Volatile.Read(ref _leaseLost) == 0)
            {
                await using var unlockCmd = new NpgsqlCommand("SELECT pg_advisory_unlock(@LockKey);", _connection)
                {
                    CommandTimeout = 5
                };
                unlockCmd.Parameters.AddWithValue("LockKey", _lockKey);
                await unlockCmd.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to explicitly release approval dispatch advisory lock {LockKey}.", _lockKey);
        }
        finally
        {
            try
            {
                await _connection.DisposeAsync();
            }
            finally
            {
                _connectionGate.Release();
                _connectionGate.Dispose();
                _disposeCts.Dispose();
                _leaseLostCts.Dispose();
                _hostLeaseSlots.Release();
            }
        }
    }

    private void OnConnectionStateChange(object sender, StateChangeEventArgs e)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        if (e.CurrentState is ConnectionState.Broken or ConnectionState.Closed)
            SignalLeaseLost($"Lock connection state changed from {e.OriginalState} to {e.CurrentState}.");
    }

    private async Task HeartbeatLoopAsync()
    {
        var token = _disposeCts.Token;
        while (!token.IsCancellationRequested && Volatile.Read(ref _disposed) == 0 && Volatile.Read(ref _leaseLost) == 0)
        {
            try
            {
                await Task.Delay(_heartbeatInterval, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (token.IsCancellationRequested || Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _leaseLost) != 0)
                break;

            var held = false;
            try
            {
                held = await VerifyStillHeldAsync(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }

            if (!held)
                break;
        }
    }

    private void SignalLeaseLost(string reason, Exception? exception = null)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        if (Interlocked.Exchange(ref _leaseLost, 1) != 0)
            return;

        if (exception is null)
        {
            _logger.LogWarning(
                "Approval dispatch advisory lock {LockKey} session lost: {Reason}",
                _lockKey,
                reason);
        }
        else
        {
            _logger.LogWarning(
                exception,
                "Approval dispatch advisory lock {LockKey} session lost: {Reason}",
                _lockKey,
                reason);
        }

        try
        {
            _leaseLostCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}

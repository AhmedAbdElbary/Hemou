using System.Data;
using System.Threading.Channels;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Backplane;

public sealed class PostgresBackplaneListener : IHostedService, IPostgresBackplaneState, IDisposable, IAsyncDisposable
{
    private readonly IOptions<DatabaseOptions> _databaseOptions;
    private readonly IOptions<PostgresBackplaneOptions> _options;
    private readonly PostgresBackplaneState _state;
    private readonly ILogger<PostgresBackplaneListener> _logger;
    private readonly IReadOnlyList<IPostgresBackplaneChannelHandler> _handlers;
    private readonly Dictionary<string, IReadOnlyList<IPostgresBackplaneChannelHandler>> _handlersByChannel;

    private CancellationTokenSource? _stoppingCts;
    private Task? _listenLoopTask;
    private int _disposed;

    public PostgresBackplaneListener(
        IOptions<DatabaseOptions> databaseOptions,
        IOptions<PostgresBackplaneOptions> options,
        PostgresBackplaneState state,
        IEnumerable<IPostgresBackplaneChannelHandler> handlers,
        ILogger<PostgresBackplaneListener> logger)
    {
        _databaseOptions = databaseOptions;
        _options = options;
        _state = state;
        _logger = logger;
        _handlers = handlers.ToArray();
        _handlersByChannel = _handlers
            .GroupBy(h => h.Channel, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<IPostgresBackplaneChannelHandler>)g.ToArray(), StringComparer.Ordinal);
    }

    public bool IsEnabled => _state.IsEnabled && _handlers.Count > 0;

    public bool IsConnected => _state.IsConnected;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!IsEnabled)
            return Task.CompletedTask;

        if (string.IsNullOrWhiteSpace(_databaseOptions.Value.Hemou))
        {
            _logger.LogWarning("PostgreSQL backplane listener is enabled but ConnectionStrings:Hemou is empty.");
            return Task.CompletedTask;
        }

        foreach (var channel in _handlersByChannel.Keys)
        {
            if (!IsValidChannelName(channel))
                throw new InvalidOperationException($"Invalid PostgreSQL LISTEN channel name '{channel}'.");
        }

        _stoppingCts = new CancellationTokenSource();
        _listenLoopTask = Task.Run(() => RunLoopAsync(_stoppingCts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _state.SetConnected(false);

        if (_stoppingCts is not null)
        {
            try
            {
                await _stoppingCts.CancelAsync();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (_listenLoopTask is not null)
        {
            try
            {
                await _listenLoopTask.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "PostgreSQL backplane listener stopped with an error.");
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _state.SetConnected(false);
        try
        {
            _stoppingCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _stoppingCts?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        await StopAsync(CancellationToken.None);
        _stoppingCts?.Dispose();
    }

    private static bool IsValidChannelName(string channel)
    {
        if (string.IsNullOrWhiteSpace(channel))
            return false;

        if (!(char.IsAsciiLetter(channel[0]) || channel[0] == '_'))
            return false;

        for (var i = 1; i < channel.Length; i++)
        {
            var c = channel[i];
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_'))
                return false;
        }

        return true;
    }

    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        var opts = _options.Value;
        var initialDelay = TimeSpan.FromSeconds(Math.Max(1, opts.ReconnectInitialDelaySeconds));
        var maxDelay = TimeSpan.FromSeconds(Math.Max(opts.ReconnectInitialDelaySeconds, opts.ReconnectMaxDelaySeconds));
        var keepaliveInterval = TimeSpan.FromSeconds(Math.Max(5, opts.KeepaliveIntervalSeconds));
        var currentDelay = initialDelay;

        var listenConnectionString = new NpgsqlConnectionStringBuilder(_databaseOptions.Value.Hemou)
        {
            Pooling = false,
            KeepAlive = Math.Max(5, opts.KeepaliveIntervalSeconds)
        }.ConnectionString;

        while (!stoppingToken.IsCancellationRequested)
        {
            var queue = Channel.CreateUnbounded<PostgresBackplaneNotification>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });

            using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            var dispatchTask = Task.Run(() => DispatchLoopAsync(queue.Reader, sessionCts.Token), CancellationToken.None);

            await using var connection = new NpgsqlConnection(listenConnectionString);
            void OnNotification(object sender, NpgsqlNotificationEventArgs e)
            {
                queue.Writer.TryWrite(new PostgresBackplaneNotification(e.Channel, e.Payload));
            }

            void OnStateChange(object sender, StateChangeEventArgs e)
            {
                if (e.CurrentState is ConnectionState.Broken or ConnectionState.Closed)
                    _state.SetConnected(false);
            }

            connection.Notification += OnNotification;
            connection.StateChange += OnStateChange;

            try
            {
                await connection.OpenAsync(stoppingToken);

                await using (var timeoutCmd = new NpgsqlCommand("SET idle_session_timeout = 0;", connection))
                {
                    await timeoutCmd.ExecuteNonQueryAsync(stoppingToken);
                }

                foreach (var channel in _handlersByChannel.Keys)
                {
                    await using var listenCmd = new NpgsqlCommand($"LISTEN {channel};", connection);
                    await listenCmd.ExecuteNonQueryAsync(stoppingToken);
                }

                foreach (var handler in _handlers)
                {
                    try
                    {
                        await handler.OnReconnectedAsync(stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(
                            ex,
                            "Backplane reconnect handler failed for channel '{Channel}'.",
                            handler.Channel);
                    }
                }

                _state.SetConnected(true);
                currentDelay = initialDelay;
                _logger.LogInformation(
                    "PostgreSQL backplane listener connected on channel(s): {Channels}",
                    string.Join(", ", _handlersByChannel.Keys));

                while (!stoppingToken.IsCancellationRequested)
                {
                    var received = await connection.WaitAsync(keepaliveInterval, stoppingToken);
                    if (!received)
                    {
                        await using var pingCmd = new NpgsqlCommand("SELECT 1;", connection)
                        {
                            CommandTimeout = 5
                        };
                        await pingCmd.ExecuteScalarAsync(stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _state.SetConnected(false);
                _logger.LogWarning(
                    ex,
                    "PostgreSQL backplane listener disconnected; retrying in {DelaySeconds}s.",
                    currentDelay.TotalSeconds);
            }
            finally
            {
                _state.SetConnected(false);
                connection.Notification -= OnNotification;
                connection.StateChange -= OnStateChange;
                queue.Writer.TryComplete();
                await sessionCts.CancelAsync();

                try
                {
                    await dispatchTask;
                }
                catch
                {
                }
            }

            if (stoppingToken.IsCancellationRequested)
                break;

            try
            {
                await Task.Delay(currentDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            var nextSeconds = Math.Min(maxDelay.TotalSeconds, currentDelay.TotalSeconds * 2);
            currentDelay = TimeSpan.FromSeconds(nextSeconds);
        }
    }

    private async Task DispatchLoopAsync(
        ChannelReader<PostgresBackplaneNotification> reader,
        CancellationToken cancellationToken)
    {
        await foreach (var notification in reader.ReadAllAsync(cancellationToken))
        {
            if (!_handlersByChannel.TryGetValue(notification.Channel, out var matchingHandlers))
                continue;

            foreach (var handler in matchingHandlers)
            {
                try
                {
                    await handler.HandleNotificationAsync(notification.Payload, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Backplane notification handler failed for channel '{Channel}'.",
                        notification.Channel);
                }
            }
        }
    }
}

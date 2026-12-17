using System.Data;
using DbUp.Engine;
using DbUp.Engine.Output;
using DbUp.Engine.Transactions;
using DbUp.Postgresql;
using Npgsql;

namespace Hemou.Infrastructure.Persistence;

public sealed class ExistingPostgresConnectionManager(
    NpgsqlConnection connection,
    string connectionString) : IConnectionManager, IDisposable
{
    private readonly PostgresqlConnectionManager _splitter = new(connectionString);
    private NpgsqlTransaction? _activeTransaction;

    public TransactionMode TransactionMode { get; set; }

    public bool IsScriptOutputLogged { get; set; }

    public int? ExecutionTimeoutSeconds { get; set; }

    public IDisposable OperationStarting(IUpgradeLog upgradeLog, List<SqlScript> executedScripts) => this;

    public void ExecuteCommandsWithManagedConnection(Action<Func<IDbCommand>> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        ExecuteCommandsWithManagedConnection<object?>(commandFactory =>
        {
            action(commandFactory);
            return null;
        });
    }

    public T ExecuteCommandsWithManagedConnection<T>(Func<Func<IDbCommand>, T> actionWithResult)
    {
        ArgumentNullException.ThrowIfNull(actionWithResult);

        if (TransactionMode == TransactionMode.SingleTransaction)
            throw new NotSupportedException("SingleTransaction mode is not supported by ExistingPostgresConnectionManager.");

        if (_activeTransaction is not null || TransactionMode == TransactionMode.NoTransaction)
            return actionWithResult(CreateCommand);

        using var transaction = connection.BeginTransaction();
        _activeTransaction = transaction;
        try
        {
            var result = actionWithResult(CreateCommand);
            transaction.Commit();
            return result;
        }
        finally
        {
            _activeTransaction = null;
        }
    }

    public IEnumerable<string> SplitScriptIntoCommands(string scriptContents)
    {
        if (TransactionMode != TransactionMode.NoTransaction)
            return _splitter.SplitScriptIntoCommands(scriptContents);

        return scriptContents
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s + ";");
    }

    public bool TryConnect(IUpgradeLog upgradeLog, out string errorMessage)
    {
        try
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT 1;";
            if (_activeTransaction is not null)
                cmd.Transaction = _activeTransaction;
            cmd.ExecuteScalar();
            errorMessage = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    public void Dispose()
    {
    }

    private IDbCommand CreateCommand()
    {
        var command = connection.CreateCommand();
        if (_activeTransaction is not null)
            command.Transaction = _activeTransaction;
        if (ExecutionTimeoutSeconds is { } timeoutSeconds)
            command.CommandTimeout = timeoutSeconds;
        return command;
    }
}

using DbUp.Engine.Output;
using Microsoft.Extensions.Logging;

namespace Hemou.Infrastructure.Persistence;

internal sealed class ScriptNameUpgradeLog(ILogger logger) : IUpgradeLog
{
    public void LogTrace(string format, params object[] args) { }
    public void LogDebug(string format, params object[] args) { }
    public void LogInformation(string format, params object[] args) =>
        logger.LogInformation("DbUp: {Message}", string.Format(format, args));
    public void LogWarning(string format, params object[] args) =>
        logger.LogWarning("DbUp: {Message}", string.Format(format, args));
    public void LogError(string format, params object[] args) =>
        logger.LogError("DbUp: {Message}", string.Format(format, args));
    public void LogError(Exception ex, string format, params object[] args) =>
        logger.LogError(ex, "DbUp: {Message}", string.Format(format, args));
}

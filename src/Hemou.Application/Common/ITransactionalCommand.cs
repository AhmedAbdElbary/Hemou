namespace Hemou.Application.Common;

/// <summary>
/// Marker interface for commands that must execute inside a Unit of Work transaction.
/// </summary>
public interface ITransactionalCommand;

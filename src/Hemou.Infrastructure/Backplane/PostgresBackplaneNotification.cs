namespace Hemou.Infrastructure.Backplane;

internal sealed record PostgresBackplaneNotification(string Channel, string Payload);

namespace Hemou.Infrastructure.Resilience;

public sealed class RateLimitRejectedException(string message) : Exception(message);

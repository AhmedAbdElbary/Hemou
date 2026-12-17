namespace Hemou.Api.Endpoints;

public sealed record ReprocessDocumentsRequest(string? Source = null, bool OnlyOutdated = false);

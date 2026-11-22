namespace Hemou.Api.Endpoints;

public sealed record ReauthorizeApprovalHttpRequest(
    int ExpectedRowVersion,
    string ExpectedPayloadHash);

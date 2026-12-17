using System.Security.Claims;
using Hemou.MockInternalApi;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddSingleton<MockEnterpriseCatalog>();
builder.Services.AddOptions<MockInternalApiStorageOptions>()
    .Bind(builder.Configuration.GetSection(MockInternalApiStorageOptions.SectionName));
builder.Services.AddSingleton<SqliteEnterpriseStore>();

builder.Services.AddOptions<MockInternalApiAuthOptions>()
    .Bind(builder.Configuration.GetSection(MockInternalApiAuthOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<MockInternalApiAuthOptions>>((options, authOptionsAccessor) =>
    {
        var authOptions = authOptionsAccessor.Value;
        options.MapInboundClaims = false;
        options.RequireHttpsMetadata = authOptions.RequireHttpsMetadata;
        if (!string.IsNullOrWhiteSpace(authOptions.Authority))
            options.Authority = authOptions.Authority;

        var validIssuers = ResolveValidIssuers(authOptions);

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuers = validIssuers.Length > 0 ? validIssuers : null,
            ValidIssuer = validIssuers.Length == 0 && !string.IsNullOrWhiteSpace(authOptions.Authority)
                ? authOptions.Authority
                : null,
            ValidateAudience = true,
            ValidAudiences = authOptions.ValidAudiences,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ClockSkew = TimeSpan.FromSeconds(authOptions.ClockSkewSeconds),
            NameClaimType = "sub"
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("RequireAssetsRead", policy => ConfigureScopePolicy(policy, MockInternalApiScopes.AssetsRead))
    .AddPolicy("RequireWorkOrdersRead", policy => ConfigureScopePolicy(policy, MockInternalApiScopes.WorkOrdersRead))
    .AddPolicy("RequireWorkOrdersWrite", policy => ConfigureScopePolicy(policy, MockInternalApiScopes.WorkOrdersWrite))
    .AddPolicy("RequireChangeRequestsRead", policy => ConfigureScopePolicy(policy, MockInternalApiScopes.ChangeRequestsRead))
    .AddPolicy("RequireChangeRequestsWrite", policy => ConfigureScopePolicy(policy, MockInternalApiScopes.ChangeRequestsWrite));

var app = builder.Build();

app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { Service = "Hemou.MockInternalApi", Status = "Healthy" }))
    .AllowAnonymous();

app.MapGet("/assets/{tag}", async (string tag, SqliteEnterpriseStore store, HttpResponse response, CancellationToken ct) =>
{
    var asset = await store.GetAssetAsync(tag, ct);
    if (asset is null)
        return Results.NotFound();

    response.Headers.ETag = asset.ETag;
    return Results.Ok(asset.Record);
}).RequireAuthorization("RequireAssetsRead");

app.MapGet("/work-orders", async (string? assetTag, SqliteEnterpriseStore store, HttpResponse response, CancellationToken ct) =>
{
    var result = await store.ListWorkOrdersAsync(assetTag, ct);
    response.Headers.ETag = result.ETag;
    return Results.Ok(result.Record);
}).RequireAuthorization("RequireWorkOrdersRead");

app.MapGet("/work-orders/{id}", async (string id, SqliteEnterpriseStore store, HttpResponse response, CancellationToken ct) =>
{
    var wo = await store.GetWorkOrderAsync(id, ct);
    if (wo is null)
        return Results.NotFound();

    response.Headers.ETag = wo.ETag;
    return Results.Ok(wo.Record);
}).RequireAuthorization("RequireWorkOrdersRead");

app.MapGet("/change-requests/{id}", async (string id, SqliteEnterpriseStore store, HttpResponse response, CancellationToken ct) =>
{
    var cr = await store.GetChangeRequestAsync(id, ct);
    if (cr is null)
        return Results.NotFound();

    response.Headers.ETag = cr.ETag;
    return Results.Ok(cr.Record);
}).RequireAuthorization("RequireChangeRequestsRead");

app.MapPost("/change-requests", async (
    CreateChangeRequestBody body,
    HttpRequest request,
    HttpResponse response,
    ClaimsPrincipal user,
    SqliteEnterpriseStore store,
    CancellationToken ct) =>
{
    if (!request.Headers.TryGetValue("Idempotency-Key", out var keyValues) ||
        string.IsNullOrWhiteSpace(keyValues.ToString()))
    {
        return Results.Problem(
            title: "Missing Idempotency-Key",
            detail: "The Idempotency-Key header is required for write operations.",
            statusCode: StatusCodes.Status400BadRequest);
    }

    if (string.IsNullOrWhiteSpace(body.AssetTag) ||
        string.IsNullOrWhiteSpace(body.Title) ||
        string.IsNullOrWhiteSpace(body.Summary))
    {
        return Results.Problem(
            title: "Invalid Request",
            detail: "AssetTag, Title, and Summary are required.",
            statusCode: StatusCodes.Status400BadRequest);
    }

    var callerSubject = user.FindFirstValue("sub") ?? "unknown";
    var result = await store.CreateChangeRequestAsync(keyValues.ToString().Trim(), body, callerSubject, ct);
    if (!string.IsNullOrWhiteSpace(result.ETag))
        response.Headers.ETag = result.ETag;

    return Results.Content(result.ResponseJson, "application/json", statusCode: result.StatusCode);
}).RequireAuthorization("RequireChangeRequestsWrite");

app.MapPatch("/work-orders/{id}", async (
    string id,
    PatchWorkOrderBody body,
    HttpRequest request,
    HttpResponse response,
    SqliteEnterpriseStore store,
    CancellationToken ct) =>
{
    if (!request.Headers.TryGetValue("If-Match", out var ifMatchValues) ||
        string.IsNullOrWhiteSpace(ifMatchValues.ToString()))
    {
        return Results.Problem(
            title: "Precondition Required",
            detail: "The If-Match header is required for PATCH operations.",
            statusCode: StatusCodes.Status428PreconditionRequired);
    }

    if (!request.Headers.TryGetValue("Idempotency-Key", out var keyValues) ||
        string.IsNullOrWhiteSpace(keyValues.ToString()))
    {
        return Results.Problem(
            title: "Missing Idempotency-Key",
            detail: "The Idempotency-Key header is required for write operations.",
            statusCode: StatusCodes.Status400BadRequest);
    }

    var result = await store.UpdateWorkOrderAsync(
        id,
        keyValues.ToString().Trim(),
        ifMatchValues.ToString().Trim(),
        body,
        ct);

    if (!string.IsNullOrWhiteSpace(result.ETag))
        response.Headers.ETag = result.ETag;

    return Results.Content(result.ResponseJson, "application/json", statusCode: result.StatusCode);
}).RequireAuthorization("RequireWorkOrdersWrite");

app.Run();

static string[] ResolveValidIssuers(MockInternalApiAuthOptions authOptions)
{
    var issuers = new HashSet<string>(StringComparer.Ordinal);
    foreach (var issuer in authOptions.ValidIssuers)
    {
        if (!string.IsNullOrWhiteSpace(issuer))
            issuers.Add(issuer.Trim());
    }

    if (!string.IsNullOrWhiteSpace(authOptions.PublicAuthority))
    {
        AddIssuerAliases(issuers, authOptions.Authority);
        AddIssuerAliases(issuers, authOptions.PublicAuthority);
    }

    return [.. issuers];
}

static void AddIssuerAliases(HashSet<string> issuers, string? value)
{
    if (string.IsNullOrWhiteSpace(value))
        return;

    var trimmed = value.Trim();
    issuers.Add(trimmed);

    var withoutTrailingSlash = trimmed.TrimEnd('/');
    if (!string.IsNullOrEmpty(withoutTrailingSlash))
        issuers.Add(withoutTrailingSlash);
}

static void ConfigureScopePolicy(AuthorizationPolicyBuilder policy, string requiredScope)
{
    policy.RequireAuthenticatedUser();
    policy.RequireAssertion(ctx => HasScope(ctx.User, requiredScope));
}

static bool HasScope(ClaimsPrincipal user, string requiredScope)
{
    foreach (var claim in user.Claims)
    {
        if (!string.Equals(claim.Type, "scope", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(claim.Type, "scp", StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        var scopes = claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (scopes.Contains(requiredScope, StringComparer.Ordinal))
            return true;
    }

    return false;
}

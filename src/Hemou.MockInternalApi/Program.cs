using System.Security.Claims;
using Hemou.MockInternalApi;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddSingleton<MockEnterpriseCatalog>();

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

        var validIssuers = authOptions.ValidIssuers
            .Where(i => !string.IsNullOrWhiteSpace(i))
            .Select(i => i.Trim())
            .ToArray();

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
    .AddPolicy("RequireChangeRequestsRead", policy => ConfigureScopePolicy(policy, MockInternalApiScopes.ChangeRequestsRead));

var app = builder.Build();

app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { Service = "Hemou.MockInternalApi", Status = "Healthy" }))
    .AllowAnonymous();

app.MapGet("/assets/{tag}", (string tag, MockEnterpriseCatalog catalog) =>
{
    var asset = catalog.GetAsset(tag);
    return asset is null ? Results.NotFound() : Results.Ok(asset);
}).RequireAuthorization("RequireAssetsRead");

app.MapGet("/work-orders", (string? assetTag, MockEnterpriseCatalog catalog) =>
{
    return Results.Ok(catalog.ListWorkOrders(assetTag));
}).RequireAuthorization("RequireWorkOrdersRead");

app.MapGet("/change-requests/{id}", (string id, MockEnterpriseCatalog catalog) =>
{
    var cr = catalog.GetChangeRequest(id);
    return cr is null ? Results.NotFound() : Results.Ok(cr);
}).RequireAuthorization("RequireChangeRequestsRead");

app.Run();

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

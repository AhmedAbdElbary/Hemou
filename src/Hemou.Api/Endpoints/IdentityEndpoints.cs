using Hemou.Application.Identity;
using Hemou.Infrastructure.Identity;
using Mediator;
using Microsoft.Extensions.Options;

namespace Hemou.Api.Endpoints;

public static class IdentityEndpoints
{
    public static void MapIdentityEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/identity/oidc-config", (HttpResponse response, IOptions<AuthOptions> authOptions) =>
        {
            var opts = authOptions.Value;
            var authority = !string.IsNullOrWhiteSpace(opts.PublicAuthority)
                ? opts.PublicAuthority.Trim()
                : opts.Authority.Trim();

            response.Headers.CacheControl = "public, max-age=300";

            return Results.Ok(new
            {
                authority,
                clientId = opts.BrowserClientId,
                scope = opts.BrowserScope
            });
        })
        .AllowAnonymous()
        .DisableRateLimiting();

        app.MapGet("/api/me", async (
            IMediator mediator,
            CancellationToken ct) =>
        {
            var profile = await mediator.Send(new GetCurrentUserProfileQuery(), ct);
            return profile is null ? Results.Unauthorized() : Results.Ok(profile);
        }).RequireAuthorization();
    }
}

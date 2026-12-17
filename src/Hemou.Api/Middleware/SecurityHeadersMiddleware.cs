using Microsoft.Extensions.Options;

namespace Hemou.Api.Middleware;

public sealed class SecurityHeadersMiddleware(
    RequestDelegate next,
    IOptions<SecurityOptions> options,
    IHostEnvironment environment)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var opts = options.Value;
        var headers = context.Response.Headers;

        headers["Content-Security-Policy"] = opts.CspPolicy;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";

        if (opts.EnableHsts && !environment.IsDevelopment())
        {
            headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
        }

        await next(context);
    }
}

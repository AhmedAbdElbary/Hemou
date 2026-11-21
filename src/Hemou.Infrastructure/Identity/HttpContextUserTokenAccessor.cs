using Hemou.Application.Identity.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Hemou.Infrastructure.Identity;

public sealed class HttpContextUserTokenAccessor(IHttpContextAccessor httpContextAccessor) : IUserTokenAccessor
{
    private const string BearerPrefix = "Bearer ";

    public string? GetAccessToken()
    {
        var authHeader = httpContextAccessor.HttpContext?.Request.Headers[HeaderNames.Authorization].ToString();
        if (string.IsNullOrWhiteSpace(authHeader) ||
            !authHeader.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = authHeader[BearerPrefix.Length..].Trim();
        return string.IsNullOrWhiteSpace(token) ? null : token;
    }
}

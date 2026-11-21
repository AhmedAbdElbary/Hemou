namespace Hemou.Application.Identity.Contracts;

public interface IUserTokenAccessor
{
    string? GetAccessToken();
}

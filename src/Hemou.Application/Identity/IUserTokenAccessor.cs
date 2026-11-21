namespace Hemou.Application.Identity;

public interface IUserTokenAccessor
{
    string? GetAccessToken();
}

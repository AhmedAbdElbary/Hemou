namespace Hemou.Application.Workflow;

public interface IUserToolRateLimiter
{
    bool TryAcquire(string userSubject);
}

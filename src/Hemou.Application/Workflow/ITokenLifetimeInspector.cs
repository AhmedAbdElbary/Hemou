namespace Hemou.Application.Workflow;

public interface ITokenLifetimeInspector
{
    TimeSpan? GetRemainingLifetime(string bearerToken);
}

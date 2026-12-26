namespace Hemou.Application.Security;

public interface IExternalEndpointValidator
{
    bool TryValidate(string endpoint, out Uri? validatedUri, out string? errorMessage);
}

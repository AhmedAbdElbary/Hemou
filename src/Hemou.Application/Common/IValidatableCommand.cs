namespace Hemou.Application.Common;

public interface IValidatableCommand
{
    IReadOnlyDictionary<string, string[]> Validate();
}

namespace Hemou.Application.Retrieval.Contracts;

public interface IIndexProfileProvider
{
    IndexProfileDescriptor Get(string profileName);
}

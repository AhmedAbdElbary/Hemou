namespace Hemou.Application.SoftwareKnowledge;

public interface ICodeRepositoryConfigProvider
{
    ConfiguredRepositorySpec? GetByName(string repositoryName);
    IReadOnlyList<ConfiguredRepositorySpec> GetAll();
}

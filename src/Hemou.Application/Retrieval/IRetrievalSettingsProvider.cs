namespace Hemou.Application.Retrieval;

public interface IRetrievalSettingsProvider
{
    ProfileRetrievalSettings GetForProfile(string profileName);
    int GetStructuredMaxRows();
    RouterBranchSettings GetRouterBranchSettings();
}

namespace Hemou.Application.Admin;

public interface IAdminParserCatalog
{
    bool IsKnownParser(string parserName);
    int? GetExpectedDimensionsForModel(string embeddingModel);
}

namespace Hemou.Application.Knowledge;

public interface IIngestionSourceRegistry
{
    IngestionSourceDescriptor? Get(string sourceName);
    IReadOnlyList<IngestionSourceDescriptor> List();
}

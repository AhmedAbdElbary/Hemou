namespace Hemou.Application.SoftwareKnowledge;

public interface IAstCodeParserRegistry
{
    IAstCodeParser? Resolve(string language);
}

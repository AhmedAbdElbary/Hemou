namespace Hemou.Domain.Knowledge.Chunking;

public interface ITokenCounter
{
    int CountTokens(string text);
}

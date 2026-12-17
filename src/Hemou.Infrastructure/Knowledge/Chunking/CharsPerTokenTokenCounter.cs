using Hemou.Application.Knowledge.Contracts;
using Hemou.Domain.Knowledge.Chunking;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Chunking;

public sealed class CharsPerTokenTokenCounter(IOptions<TokenCounterOptions> options) : ITokenCounter, ITextTokenCounter
{
    public int CountTokens(string text)
    {
        if (string.IsNullOrEmpty(text))
            return 0;

        var opts = options.Value;
        var baseTokens = text.Length / opts.CharsPerToken;
        return (int)Math.Ceiling(baseTokens * (1.0 + opts.SafetyMarginRatio));
    }
}

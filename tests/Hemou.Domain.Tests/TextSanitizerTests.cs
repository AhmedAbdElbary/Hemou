using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Domain.Tests;

public sealed class TextSanitizerTests
{
    [Fact]
    public void Sanitize_RemovesControlCharsNulBomZeroWidth_AndNormalizesLineEndingsAndUnicode()
    {
        var dirty = "\uFEFFHello\0\u200B  \u0007World\r\n\r\n\r\nCafe\u0301\u0085\tLine2";

        var clean = TextSanitizer.Sanitize(dirty);

        Assert.Equal("Hello World\n\nCafé\tLine2", clean);
    }

    [Fact]
    public void Sanitize_NullOrEmpty_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, TextSanitizer.Sanitize(null));
        Assert.Equal(string.Empty, TextSanitizer.Sanitize(string.Empty));
    }
}

namespace Hemou.Application.Knowledge.Formats;

public interface IFormatRegistry
{
    FormatDecision Resolve(string extension, string detectedMimeType, long byteSize);
}

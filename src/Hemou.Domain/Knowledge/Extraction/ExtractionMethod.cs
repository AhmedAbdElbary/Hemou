namespace Hemou.Domain.Knowledge.Extraction;

public enum ExtractionMethod
{
    ZoneTemplate = 0,
    LabelPosition = 1,
    Validator = 2,
    LlmFallback = 3,
    HumanCorrection = 4
}

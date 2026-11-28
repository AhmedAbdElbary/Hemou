namespace Hemou.Application.Audit;

public interface IPiiRedactor
{
    string RedactText(string input);
    string RedactJson(string json);
}

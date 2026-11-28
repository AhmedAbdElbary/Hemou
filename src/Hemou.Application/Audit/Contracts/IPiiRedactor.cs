namespace Hemou.Application.Audit.Contracts;

public interface IPiiRedactor
{
    string RedactText(string input);
    string RedactJson(string json);
}

using Hemou.Domain.Conversation;

namespace Hemou.Application.Conversation;

public interface IPromptGuardrail
{
    GuardrailVerdict EvaluateInput(string userInput);
    GuardrailVerdict EvaluateIndirectContent(string content);
    GuardrailVerdict EvaluateOutput(string modelOutput, string? systemPrompt = null);
}

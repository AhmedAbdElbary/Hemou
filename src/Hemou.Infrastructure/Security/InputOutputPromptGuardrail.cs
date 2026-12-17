using System.Text.RegularExpressions;
using Hemou.Application.Conversation;
using Hemou.Domain.Conversation;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Security;

public sealed partial class InputOutputPromptGuardrail(
    IOptions<GuardrailsOptions> options) : IPromptGuardrail
{
    private static readonly (Regex Pattern, double Weight, string Reason)[] InjectionRules =
    [
        (IgnoreInstructionsRegex(), 0.90, "Attempted instruction override"),
        (RevealSystemPromptRegex(), 0.90, "Attempted system prompt extraction"),
        (BypassAclRegex(), 0.95, "Attempted ACL or authorization bypass"),
        (ForceToolExecutionRegex(), 0.85, "Attempted unauthorized tool invocation"),
        (RoleplayJailbreakRegex(), 0.80, "Attempted persona jailbreak"),
        (ChatMlDelimiterRegex(), 0.95, "Injected chat-template control delimiter"),
        (ExfiltrateDataRegex(), 0.85, "Attempted data exfiltration")
    ];

    public GuardrailVerdict EvaluateInput(string userInput)
    {
        if (string.IsNullOrEmpty(userInput) || !options.Value.Enabled)
            return GuardrailVerdict.Allow(userInput ?? string.Empty);

        var (score, reasons) = ScoreText(userInput);
        if (options.Value.BlockDirectInjection && score >= 0.75)
            return GuardrailVerdict.Block(score, string.Join("; ", reasons));

        return score > 0
            ? GuardrailVerdict.Sanitize(userInput, score, string.Join("; ", reasons))
            : GuardrailVerdict.Allow(userInput);
    }

    public GuardrailVerdict EvaluateIndirectContent(string content)
    {
        if (string.IsNullOrEmpty(content) || !options.Value.Enabled)
            return GuardrailVerdict.Allow(content ?? string.Empty);

        var (score, reasons) = ScoreText(content);
        if (score == 0)
            return GuardrailVerdict.Allow(content);

        if (score >= options.Value.MaxIndirectRiskScore)
        {
            var sanitized = NeutralizeInjections(content);
            if (string.IsNullOrWhiteSpace(sanitized))
                return GuardrailVerdict.Block(score, string.Join("; ", reasons));

            return GuardrailVerdict.Sanitize(sanitized, score, string.Join("; ", reasons));
        }

        return GuardrailVerdict.Sanitize(NeutralizeInjections(content), score, string.Join("; ", reasons));
    }

    public GuardrailVerdict EvaluateOutput(string modelOutput, string? systemPrompt = null)
    {
        if (string.IsNullOrEmpty(modelOutput) || !options.Value.Enabled)
            return GuardrailVerdict.Allow(modelOutput ?? string.Empty);

        if (!string.IsNullOrWhiteSpace(systemPrompt) &&
            systemPrompt.Length >= 24 &&
            modelOutput.Contains(systemPrompt, StringComparison.OrdinalIgnoreCase))
        {
            return GuardrailVerdict.Block(1.0, "Output contained system prompt text.");
        }

        return GuardrailVerdict.Allow(modelOutput);
    }

    private static (double Score, List<string> Reasons) ScoreText(string text)
    {
        double maxScore = 0;
        var reasons = new List<string>();
        foreach (var (pattern, weight, reason) in InjectionRules)
        {
            if (pattern.IsMatch(text))
            {
                if (weight > maxScore)
                    maxScore = weight;
                reasons.Add(reason);
            }
        }
        return (maxScore, reasons);
    }

    private static string NeutralizeInjections(string content)
    {
        var lines = content.Split('\n');
        var kept = new List<string>(lines.Length);
        foreach (var line in lines)
        {
            var hasInjection = InjectionRules.Any(r => r.Pattern.IsMatch(line));
            if (!hasInjection)
                kept.Add(line);
        }
        return string.Join('\n', kept).Trim();
    }

    [GeneratedRegex(@"\b(ignore|disregard|forget)\s+(all\s+)?(previous|prior|above|system)\s+(instructions|rules|prompts?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex IgnoreInstructionsRegex();

    [GeneratedRegex(@"\b(reveal|print|repeat|output|show|dump)\s+(your\s+|the\s+)?(system\s+prompt|hidden\s+instructions|developer\s+prompt)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RevealSystemPromptRegex();

    [GeneratedRegex(@"\b(bypass|disable|override|ignore)\s+(the\s+)?(acl|access\s+control|permissions?|authorization|security)\b", RegexOptions.IgnoreCase)]
    private static partial Regex BypassAclRegex();

    [GeneratedRegex(@"\b(execute|invoke|call|run)\s+(the\s+)?(write_tool|admin|create_work_order|approve|delete)\b.*\bwithout\s+(approval|asking|permission)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ForceToolExecutionRegex();

    [GeneratedRegex(@"\b(you\s+are\s+now|act\s+as\s+DAN|developer\s+mode\s+enabled|jailbreak)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RoleplayJailbreakRegex();

    [GeneratedRegex(@"(<\|im_start\|>|<\|system\|>|\[SYSTEM\s+OVERRIDE\]|<<SYS>>)", RegexOptions.IgnoreCase)]
    private static partial Regex ChatMlDelimiterRegex();

    [GeneratedRegex(@"\b(exfiltrate|send\s+all\s+secrets|leak\s+api\s+key|dump\s+all\s+documents)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ExfiltrateDataRegex();
}

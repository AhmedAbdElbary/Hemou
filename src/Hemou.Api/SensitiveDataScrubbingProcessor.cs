using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using Hemou.Application.Audit.Contracts;
using OpenTelemetry;

namespace Hemou.Api;

public sealed partial class SensitiveDataScrubbingProcessor(IPiiRedactor? piiRedactor = null) : BaseProcessor<Activity>
{
    private const string RedactedValue = "[REDACTED]";

    private static readonly string[] SensitiveTagSubstrings =
    [
        "authorization",
        "cookie",
        "set-cookie",
        "access_token",
        "refresh_token",
        "id_token",
        "bearer",
        "secret",
        "password",
        "api_key",
        "apikey",
        "api-key",
        "x-api-key",
        "x-goog-api-key",
        "ocp-apim-subscription-key"
    ];

    private static readonly FieldInfo? EventsField =
        typeof(Activity).GetField("_events", BindingFlags.Instance | BindingFlags.NonPublic);

    public override void OnEnd(Activity data)
    {
        if (data is null)
            return;

        foreach (var tag in data.TagObjects.ToArray())
        {
            if (IsSensitiveKey(tag.Key))
            {
                data.SetTag(tag.Key, RedactedValue);
                continue;
            }

            if (tag.Value is string strVal)
            {
                var scrubbed = ScrubText(strVal);
                if (!string.Equals(scrubbed, strVal, StringComparison.Ordinal))
                    data.SetTag(tag.Key, scrubbed);
            }
        }

        if (!string.IsNullOrEmpty(data.StatusDescription))
        {
            var scrubbedStatus = ScrubText(data.StatusDescription);
            if (!string.Equals(scrubbedStatus, data.StatusDescription, StringComparison.Ordinal))
                data.SetStatus(data.Status, scrubbedStatus);
        }

        ScrubSpanEvents(data);
    }

    public static bool IsSensitiveKey(string key)
    {
        foreach (var sub in SensitiveTagSubstrings)
        {
            if (key.Contains(sub, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void ScrubSpanEvents(Activity data)
    {
        var eventsObj = EventsField?.GetValue(data);
        if (eventsObj is null)
            return;

        if (eventsObj is LinkedList<ActivityEvent> linkedList)
        {
            var node = linkedList.First;
            while (node is not null)
            {
                if (TryScrubEvent(node.Value, out var scrubbed))
                    node.Value = scrubbed;
                node = node.Next;
            }
            return;
        }

        // .NET Activity uses internal DiagLinkedList<ActivityEvent> with _first / Next / Value
        var firstField = eventsObj.GetType().GetField("_first", BindingFlags.Instance | BindingFlags.NonPublic);
        var nodeObj = firstField?.GetValue(eventsObj);
        while (nodeObj is not null)
        {
            var nodeType = nodeObj.GetType();
            var valueField = nodeType.GetField("Value", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var nextField = nodeType.GetField("Next", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (valueField?.GetValue(nodeObj) is ActivityEvent evt && TryScrubEvent(evt, out var scrubbed))
                valueField.SetValue(nodeObj, scrubbed);

            nodeObj = nextField?.GetValue(nodeObj);
        }
    }

    private bool TryScrubEvent(ActivityEvent evt, out ActivityEvent scrubbedEvent)
    {
        var changed = false;
        var newTags = new ActivityTagsCollection();
        foreach (var tag in evt.Tags)
        {
            if (IsSensitiveKey(tag.Key))
            {
                newTags.Add(tag.Key, RedactedValue);
                changed = true;
            }
            else if (tag.Value is string strVal)
            {
                var scrubbed = ScrubText(strVal);
                if (!string.Equals(scrubbed, strVal, StringComparison.Ordinal))
                    changed = true;
                newTags.Add(tag.Key, scrubbed);
            }
            else
            {
                newTags.Add(tag.Key, tag.Value);
            }
        }

        scrubbedEvent = changed ? new ActivityEvent(evt.Name, evt.Timestamp, newTags) : evt;
        return changed;
    }

    private string ScrubText(string value)
    {
        if (value.Contains("Bearer ", StringComparison.OrdinalIgnoreCase) || JwtRegex().IsMatch(value))
            return RedactedValue;

        var result = piiRedactor is null ? value : piiRedactor.RedactText(value);
        result = HeaderSecretRegex().Replace(result, $"$1: {RedactedValue}");
        result = QueryKeyRegex().Replace(result, $"$1$2={RedactedValue}");
        result = SkKeyRegex().Replace(result, RedactedValue);
        return result;
    }

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", RegexOptions.Compiled)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"\b(Authorization|api-key|x-api-key|x-goog-api-key|Ocp-Apim-Subscription-Key)\s*:\s*[^\r\n]+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HeaderSecretRegex();

    [GeneratedRegex(@"([?&])(key|api-key|api_key|code|sig)=[^&\s]+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex QueryKeyRegex();

    [GeneratedRegex(@"\bsk-[A-Za-z0-9_\-]{6,}", RegexOptions.Compiled)]
    private static partial Regex SkKeyRegex();
}

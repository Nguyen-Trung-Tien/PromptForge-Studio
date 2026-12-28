using System.Text.RegularExpressions;
using Serilog.Core;
using Serilog.Events;

namespace PromptForge.Infrastructure.Logging;

public sealed partial class SecretScrubbingEnricher : ILogEventEnricher
{
    public const string RedactedValue = "***REDACTED***";

    private static readonly string[] SensitiveKeyFragments =
    [
        "apikey",
        "api_key",
        "token",
        "secret",
        "password",
        "passwd",
        "authorization",
        "credential",
        "privatekey"
    ];

    [GeneratedRegex(@"(?i)Bearer\s+[A-Za-z0-9\-\._~\+\/]+=*", RegexOptions.CultureInvariant)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"\bsk-[A-Za-z0-9_\-]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex OpenAiKeyRegex();

    [GeneratedRegex(@"\bghp_[A-Za-z0-9]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex GitHubTokenRegex();

    [GeneratedRegex(@"\bAIza[A-Za-z0-9_\-]{20,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex GoogleApiKeyRegex();

    [GeneratedRegex(@"(?i)\b(api[_-]?key|token|secret|password)\s*([:=])\s*([^\s,;\""'\}]+)", RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecretRegex();

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(propertyFactory);

        if (!logEvent.Properties.ContainsKey("CorrelationId"))
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("CorrelationId", "none"));
        }

        var propertyNames = logEvent.Properties.Keys.ToList();
        foreach (var name in propertyNames)
        {
            var originalValue = logEvent.Properties[name];
            if (IsSensitiveKey(name))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, new ScalarValue(RedactedValue)));
                continue;
            }

            var scrubbed = ScrubValue(originalValue);
            if (!ReferenceEquals(scrubbed, originalValue))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, scrubbed));
            }
        }
    }

    public static bool IsSensitiveKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var normalized = key.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        foreach (var fragment in SensitiveKeyFragments)
        {
            if (normalized.Contains(fragment, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static string ScrubText(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        var result = BearerRegex().Replace(input, $"Bearer {RedactedValue}");
        result = OpenAiKeyRegex().Replace(result, RedactedValue);
        result = GitHubTokenRegex().Replace(result, RedactedValue);
        result = GoogleApiKeyRegex().Replace(result, RedactedValue);
        result = KeyValueSecretRegex().Replace(result, $"$1$2{RedactedValue}");
        return result;
    }

    private static LogEventPropertyValue ScrubValue(LogEventPropertyValue value)
    {
        switch (value)
        {
            case ScalarValue { Value: string str }:
                var scrubbed = ScrubText(str);
                return string.Equals(scrubbed, str, StringComparison.Ordinal)
                    ? value
                    : new ScalarValue(scrubbed);

            case SequenceValue seq:
                var changedSeq = false;
                var newElements = new List<LogEventPropertyValue>(seq.Elements.Count);
                foreach (var elem in seq.Elements)
                {
                    var scrubbedElem = ScrubValue(elem);
                    if (!ReferenceEquals(scrubbedElem, elem))
                    {
                        changedSeq = true;
                    }

                    newElements.Add(scrubbedElem);
                }

                return changedSeq ? new SequenceValue(newElements) : value;

            case StructureValue structure:
                var changedStruct = false;
                var newProps = new List<LogEventProperty>(structure.Properties.Count);
                foreach (var prop in structure.Properties)
                {
                    if (IsSensitiveKey(prop.Name))
                    {
                        changedStruct = true;
                        newProps.Add(new LogEventProperty(prop.Name, new ScalarValue(RedactedValue)));
                    }
                    else
                    {
                        var scrubbedPropVal = ScrubValue(prop.Value);
                        if (!ReferenceEquals(scrubbedPropVal, prop.Value))
                        {
                            changedStruct = true;
                        }

                        newProps.Add(new LogEventProperty(prop.Name, scrubbedPropVal));
                    }
                }

                return changedStruct ? new StructureValue(newProps, structure.TypeTag) : value;

            case DictionaryValue dict:
                var changedDict = false;
                var newDict = new List<KeyValuePair<ScalarValue, LogEventPropertyValue>>(dict.Elements.Count);
                foreach (var kv in dict.Elements)
                {
                    var keyText = kv.Key.Value?.ToString() ?? string.Empty;
                    if (IsSensitiveKey(keyText))
                    {
                        changedDict = true;
                        newDict.Add(new KeyValuePair<ScalarValue, LogEventPropertyValue>(kv.Key, new ScalarValue(RedactedValue)));
                    }
                    else
                    {
                        var scrubbedVal = ScrubValue(kv.Value);
                        if (!ReferenceEquals(scrubbedVal, kv.Value))
                        {
                            changedDict = true;
                        }

                        newDict.Add(new KeyValuePair<ScalarValue, LogEventPropertyValue>(kv.Key, scrubbedVal));
                    }
                }

                return changedDict ? new DictionaryValue(newDict) : value;

            default:
                return value;
        }
    }
}

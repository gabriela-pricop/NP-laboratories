using System.Text.RegularExpressions;

namespace MessageBroker.Core;

public static partial class Validation
{
    public const int MaxSenderLength = 64;
    public const int MaxBodyLength = 32 * 1024;

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex TopicPattern();

    public static bool IsValidTopic(string? topic) =>
        !string.IsNullOrEmpty(topic) && TopicPattern().IsMatch(topic);

    public static string? ValidatePublish(string? topic, string? sender, string? body)
    {
        if (!IsValidTopic(topic))
            return "topic must match [A-Za-z0-9][A-Za-z0-9._-]{0,63}";
        if (string.IsNullOrWhiteSpace(sender))
            return "sender is required";
        if (sender.Length > MaxSenderLength)
            return $"sender must be at most {MaxSenderLength} characters";
        if (body is null)
            return "body is required";
        if (body.Length > MaxBodyLength)
            return $"body must be at most {MaxBodyLength} characters";
        return null;
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace MessageBroker.Core;

public enum AuthDecision
{
    Allowed,

    Unauthenticated,

    Forbidden
}

public sealed record AuthResult(AuthDecision Decision, string PublisherName, string Reason)
{
    public bool IsAllowed => Decision == AuthDecision.Allowed;
}

public sealed class PublisherToken
{
    public string Token { get; set; } = "";
    public string Name { get; set; } = "";

    public List<string> Topics { get; set; } = new();

    public bool Allows(string topic) =>
        Topics.Any(t => t == "*" || string.Equals(t, topic, StringComparison.Ordinal));
}

public sealed class TokenStore
{
    public const string BearerPrefix = "Bearer ";

    private readonly Dictionary<string, PublisherToken> _byToken;

    private TokenStore(Dictionary<string, PublisherToken> byToken, bool enabled)
    {
        _byToken = byToken;
        Enabled = enabled;
    }

    public bool Enabled { get; }

    public int Count => _byToken.Count;

    public static TokenStore Load(string? path, BrokerLog log)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            log.Info($"no token file at '{path}': publishing is open (Task 3 off)");
            return new TokenStore(new Dictionary<string, PublisherToken>(StringComparer.Ordinal), enabled: false);
        }

        try
        {
            var json = File.ReadAllText(path);
            var tokens = JsonSerializer.Deserialize<List<PublisherToken>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.Never
            }) ?? new List<PublisherToken>();

            var map = new Dictionary<string, PublisherToken>(StringComparer.Ordinal);
            foreach (var token in tokens)
            {
                if (string.IsNullOrWhiteSpace(token.Token))
                {
                    log.Error("a token entry without a token value was ignored");
                    continue;
                }
                map[token.Token] = token;
            }

            log.Info($"loaded {map.Count} token(s) from '{path}': publishing needs a Bearer token");
            return new TokenStore(map, enabled: true);
        }
        catch (Exception ex)
        {
            log.Error($"could not read the token file '{path}'; every publish will be refused", ex);
            return new TokenStore(new Dictionary<string, PublisherToken>(StringComparer.Ordinal), enabled: true);
        }
    }

    public AuthResult Authorize(string? authorizationValue, string topic)
    {
        if (!Enabled)
            return new AuthResult(AuthDecision.Allowed, "anonymous", "tokens off");

        if (string.IsNullOrWhiteSpace(authorizationValue))
            return new AuthResult(AuthDecision.Unauthenticated, "-", "no token");

        var value = authorizationValue.Trim();
        if (!value.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return new AuthResult(AuthDecision.Unauthenticated, "-", "not a Bearer token");

        var token = value[BearerPrefix.Length..].Trim();
        if (token.Length == 0 || !_byToken.TryGetValue(token, out var publisher))
            return new AuthResult(AuthDecision.Unauthenticated, "-", "unknown token");

        return publisher.Allows(topic)
            ? new AuthResult(AuthDecision.Allowed, publisher.Name, "ok")
            : new AuthResult(AuthDecision.Forbidden, publisher.Name, $"not allowed on '{topic}'");
    }
}

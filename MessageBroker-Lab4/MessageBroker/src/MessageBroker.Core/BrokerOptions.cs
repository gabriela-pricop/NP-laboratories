namespace MessageBroker.Core;

public sealed class BrokerOptions
{
    public string DataDirectory { get; init; } = "data";

    public string TokensFile { get; init; } = Path.Combine("config", "tokens.json");

    public string LogFile { get; init; } = "broker.log";

    public TimeSpan SubscriberWriteTimeout { get; init; } = TimeSpan.FromSeconds(5);
}

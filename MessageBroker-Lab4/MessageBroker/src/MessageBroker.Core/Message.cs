namespace MessageBroker.Core;

public sealed record Message(
    long Id,
    string Topic,
    string Sender,
    string Body,
    DateTimeOffset Time);

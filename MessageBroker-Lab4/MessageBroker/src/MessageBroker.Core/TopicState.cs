namespace MessageBroker.Core;

public sealed class TopicState
{
    private readonly List<Message> _messages;

    public TopicState(string topic, long nextId = 1, IEnumerable<Message>? messages = null)
    {
        Topic = topic;
        NextId = nextId;
        _messages = messages is null ? new List<Message>() : new List<Message>(messages);
    }

    public object Gate { get; } = new();

    public string Topic { get; }

    public long NextId { get; private set; }

    public int Count => _messages.Count;

    public IReadOnlyList<Message> Messages => _messages;

    public Message Append(string sender, string body)
    {
        var message = new Message(NextId, Topic, sender, body, DateTimeOffset.Now);
        NextId++;
        _messages.Add(message);
        return message;
    }
}

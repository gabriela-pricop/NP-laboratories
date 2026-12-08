using System.Collections.Concurrent;

namespace MessageBroker.Core;

public interface ISubscriberSink : IDisposable
{
    string Id { get; }

    string Client { get; }

    Task WriteAsync(Message message, CancellationToken cancellationToken);
}

public sealed class SubscriptionRegistry
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, ISubscriberSink>> _byTopic =
        new(StringComparer.Ordinal);

    public void Add(string topic, ISubscriberSink sink)
    {
        var sinks = _byTopic.GetOrAdd(topic, _ => new ConcurrentDictionary<string, ISubscriberSink>(StringComparer.Ordinal));
        sinks[sink.Id] = sink;
    }

    public void Remove(string topic, string sinkId)
    {
        if (_byTopic.TryGetValue(topic, out var sinks))
            sinks.TryRemove(sinkId, out _);
    }

    public ISubscriberSink[] SinksFor(string topic) =>
        _byTopic.TryGetValue(topic, out var sinks) ? sinks.Values.ToArray() : Array.Empty<ISubscriberSink>();

    public int CountFor(string topic) =>
        _byTopic.TryGetValue(topic, out var sinks) ? sinks.Count : 0;

    public int Total => _byTopic.Values.Sum(s => s.Count);

    public void DisposeAll()
    {
        foreach (var sinks in _byTopic.Values)
        {
            foreach (var sink in sinks.Values)
            {
                try { sink.Dispose(); } catch { }
            }
            sinks.Clear();
        }
    }
}

using System.Collections.Concurrent;
using System.Threading.Channels;

namespace MessageBroker.Core;

public sealed record TopicInfo(string Topic, int Messages, long NextId, int Subscribers);

public sealed class BrokerCore : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, TopicState> _topics;
    private readonly Channel<Message> _queue;
    private readonly MessageStore _store;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Task _deliveryTask;
    private bool _disposed;

    private BrokerCore(BrokerOptions options, BrokerLog log, MessageStore store, Dictionary<string, TopicState> topics)
    {
        Options = options;
        Log = log;
        _store = store;
        _topics = new ConcurrentDictionary<string, TopicState>(topics, StringComparer.Ordinal);
        Tokens = TokenStore.Load(options.TokensFile, log);
        Subscriptions = new SubscriptionRegistry();

        _queue = Channel.CreateUnbounded<Message>(new UnboundedChannelOptions
        {
            SingleReader = true,
            AllowSynchronousContinuations = false
        });

        var worker = new DeliveryWorker(_queue.Reader, Subscriptions, log, options.SubscriberWriteTimeout);
        _deliveryTask = Task.Run(() => worker.RunAsync(_stopping.Token));
    }

    public BrokerOptions Options { get; }
    public BrokerLog Log { get; }
    public TokenStore Tokens { get; }
    public SubscriptionRegistry Subscriptions { get; }

    public static BrokerCore Start(BrokerOptions options, BrokerLog log)
    {
        var store = new MessageStore(options.DataDirectory, log);
        var topics = store.LoadAll();
        log.Info($"data folder: {store.DataDirectory}");
        return new BrokerCore(options, log, store, topics);
    }

    public Message Publish(string topic, string sender, string body)
    {
        var state = _topics.GetOrAdd(topic, t => new TopicState(t));

        lock (state.Gate)
        {
            var message = state.Append(sender, body);

            _store.Save(topic, state.NextId, state.Messages);

            if (!_queue.Writer.TryWrite(message))
                throw new InvalidOperationException("the delivery queue is closed");

            return message;
        }
    }

    public IReadOnlyList<TopicInfo> ListTopics()
    {
        var list = new List<TopicInfo>();
        foreach (var pair in _topics)
        {
            var state = pair.Value;
            lock (state.Gate)
            {
                list.Add(new TopicInfo(state.Topic, state.Count, state.NextId, Subscriptions.CountFor(state.Topic)));
            }
        }
        return list.OrderBy(t => t.Topic, StringComparer.Ordinal).ToList();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;

        _queue.Writer.TryComplete();
        _stopping.Cancel();

        try
        {
            await _deliveryTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Subscriptions.DisposeAll();

        _stopping.Dispose();
    }
}

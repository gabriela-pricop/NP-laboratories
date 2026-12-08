using System.Threading.Channels;

namespace MessageBroker.Core;

public sealed class DeliveryWorker
{
    private readonly ChannelReader<Message> _queue;
    private readonly SubscriptionRegistry _subscriptions;
    private readonly BrokerLog _log;
    private readonly TimeSpan _writeTimeout;

    public DeliveryWorker(
        ChannelReader<Message> queue,
        SubscriptionRegistry subscriptions,
        BrokerLog log,
        TimeSpan writeTimeout)
    {
        _queue = queue;
        _subscriptions = subscriptions;
        _log = log;
        _writeTimeout = writeTimeout;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var message in _queue.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await DeliverAsync(message, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log.Error("delivery worker stopped unexpectedly", ex);
        }
    }

    private async Task DeliverAsync(Message message, CancellationToken cancellationToken)
    {
        var sinks = _subscriptions.SinksFor(message.Topic);
        if (sinks.Length == 0)
        {
            _log.Delivery("-", message.Topic, message.Id, "no subscriber");
            return;
        }

        foreach (var sink in sinks)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_writeTimeout);

            try
            {
                await sink.WriteAsync(message, timeout.Token).ConfigureAwait(false);
                _log.Delivery(sink.Client, message.Topic, message.Id, "delivered");
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _subscriptions.Remove(message.Topic, sink.Id);
                var reason = ex is OperationCanceledException ? "too slow" : ex.GetType().Name;
                _log.Delivery(sink.Client, message.Topic, message.Id, $"dropped subscriber ({reason})");
                try { sink.Dispose(); } catch { }
            }
        }
    }
}

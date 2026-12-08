using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using MessageBroker.Core;
using Contract = global::MessageBroker.Contracts;
using CoreMessage = global::MessageBroker.Core.Message;

namespace MessageBroker.Grpc.Broker;

public sealed class GrpcSubscriberSink : ISubscriberSink
{
    private readonly IServerStreamWriter<Contract.Message> _stream;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly CancellationTokenSource _closed = new();

    public GrpcSubscriberSink(string id, string peer, IServerStreamWriter<Contract.Message> stream)
    {
        Id = id;
        Client = $"{id} {peer}";
        _stream = stream;
    }

    public string Id { get; }
    public string Client { get; }

    public CancellationToken Closed => _closed.Token;

    public async Task WriteAsync(CoreMessage message, CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _stream.WriteAsync(ToContract(message)).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public static Contract.Message ToContract(CoreMessage message) => new()
    {
        Id = message.Id,
        Topic = message.Topic,
        Sender = message.Sender,
        Body = message.Body,
        Time = Timestamp.FromDateTimeOffset(message.Time)
    };

    public void Dispose()
    {
        try
        {
            if (!_closed.IsCancellationRequested)
                _closed.Cancel();
        }
        catch
        {
        }
    }
}

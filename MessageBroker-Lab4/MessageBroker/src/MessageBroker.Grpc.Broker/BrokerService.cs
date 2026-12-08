using Grpc.Core;
using MessageBroker.Core;
using Contract = global::MessageBroker.Contracts;

namespace MessageBroker.Grpc.Broker;

public sealed class BrokerService : Contract.Broker.BrokerBase
{
    private static int _subscriberNumber;

    private readonly BrokerCore _core;

    public BrokerService(BrokerCore core) => _core = core;

    public override Task<Contract.PublishReply> Publish(Contract.PublishRequest request, ServerCallContext context)
    {
        var problem = Validation.ValidatePublish(request.Topic, request.Sender, request.Body);
        if (problem is not null)
            throw new RpcException(new Status(StatusCode.InvalidArgument, problem));

        var message = _core.Publish(request.Topic, request.Sender, request.Body);

        return Task.FromResult(new Contract.PublishReply
        {
            Message = GrpcSubscriberSink.ToContract(message)
        });
    }

    public override async Task Subscribe(
        Contract.SubscribeRequest request,
        IServerStreamWriter<Contract.Message> responseStream,
        ServerCallContext context)
    {
        if (!Validation.IsValidTopic(request.Topic))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "that is not a valid topic name"));

        var id = $"sub#{Interlocked.Increment(ref _subscriberNumber)}";
        var sink = new GrpcSubscriberSink(id, context.Peer, responseStream);

        _core.Subscriptions.Add(request.Topic, sink);
        _core.Log.Subscription(sink.Client, request.Topic, "subscribed");

        var linked = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken, sink.Closed);
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            linked.Dispose();
            _core.Subscriptions.Remove(request.Topic, sink.Id);
            sink.Dispose();
            _core.Log.Subscription(sink.Client, request.Topic, "forgotten");
        }
    }

    public override Task<Contract.ListTopicsReply> ListTopics(
        Contract.ListTopicsRequest request,
        ServerCallContext context)
    {
        var reply = new Contract.ListTopicsReply();
        foreach (var topic in _core.ListTopics())
        {
            reply.Topics.Add(new Contract.TopicInfo
            {
                Topic = topic.Topic,
                Messages = topic.Messages,
                NextId = topic.NextId,
                Subscribers = topic.Subscribers
            });
        }
        return Task.FromResult(reply);
    }
}

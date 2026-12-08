using Grpc.Core;
using Grpc.Core.Interceptors;
using MessageBroker.Core;
using Contract = global::MessageBroker.Contracts;

namespace MessageBroker.Grpc.Broker;

public sealed class LoggingAuthInterceptor : Interceptor
{
    private const string AuthorizationKey = "authorization";

    private readonly BrokerCore _core;

    public LoggingAuthInterceptor(BrokerCore core) => _core = core;

    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        var client = context.Peer;
        var method = context.Method;
        var topic = (request as Contract.PublishRequest)?.Topic;

        try
        {
            if (request is Contract.PublishRequest publish)
                Authorize(context, publish.Topic, client, method);

            var response = await continuation(request, context).ConfigureAwait(false);

            var id = (response as Contract.PublishReply)?.Message?.Id;
            _core.Log.Request(client, method, topic, id, "OK");
            return response;
        }
        catch (RpcException ex)
        {
            _core.Log.Request(client, method, topic, null, $"{ex.StatusCode}: {ex.Status.Detail}");
            throw;
        }
        catch (Exception ex)
        {
            _core.Log.Error($"unhandled failure in {method} for {client}", ex);
            throw new RpcException(new Status(StatusCode.Internal, "the broker could not handle this request"));
        }
    }

    public override async Task ServerStreamingServerHandler<TRequest, TResponse>(
        TRequest request,
        IServerStreamWriter<TResponse> responseStream,
        ServerCallContext context,
        ServerStreamingServerMethod<TRequest, TResponse> continuation)
    {
        var client = context.Peer;
        var method = context.Method;
        var topic = (request as Contract.SubscribeRequest)?.Topic;

        _core.Log.Request(client, method, topic, null, "stream open");

        try
        {
            await continuation(request, responseStream, context).ConfigureAwait(false);
            _core.Log.Request(client, method, topic, null, "stream closed");
        }
        catch (RpcException ex)
        {
            _core.Log.Request(client, method, topic, null, $"{ex.StatusCode}: {ex.Status.Detail}");
            throw;
        }
        catch (Exception ex)
        {
            _core.Log.Error($"unhandled failure in {method} for {client}", ex);
            throw new RpcException(new Status(StatusCode.Internal, "the broker could not handle this stream"));
        }
    }

    private void Authorize(ServerCallContext context, string topic, string client, string method)
    {
        var header = context.RequestHeaders.GetValue(AuthorizationKey);
        var result = _core.Tokens.Authorize(header, topic);

        switch (result.Decision)
        {
            case AuthDecision.Unauthenticated:
                throw new RpcException(new Status(StatusCode.Unauthenticated, result.Reason));
            case AuthDecision.Forbidden:
                throw new RpcException(new Status(StatusCode.PermissionDenied,
                    $"publisher '{result.PublisherName}' may not publish to '{topic}'"));
        }
    }
}

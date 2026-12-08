using Grpc.Core;
using Grpc.Net.Client;
using Contract = global::MessageBroker.Contracts;

namespace MessageBroker.Grpc.Subscriber;

internal static class Program
{
    private const string Usage = """
        subscriber-grpc <broker-url> <topic> [--once]

          subscriber-grpc http://localhost:7070 grades
          subscriber-grpc http://192.168.1.7:7070 news --once

        --once stops when the stream ends instead of waiting for the broker to come back.
        """;

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private static async Task<int> Main(string[] args)
    {
        if (args.Length < 2 || args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine(Usage);
            return args.Length < 2 ? 2 : 0;
        }

        var brokerUrl = args[0].TrimEnd('/');
        var topic = args[1];
        var once = args.Contains("--once");

        using var stopping = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stopping.Cancel();
        };

        using var channel = GrpcChannel.ForAddress(brokerUrl);
        var client = new Contract.Broker.BrokerClient(channel);

        Console.WriteLine($"subscribed to '{topic}' at {brokerUrl}");

        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(client, topic, stopping.Token).ConfigureAwait(false);
                Console.Error.WriteLine("the broker closed the stream");
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled && stopping.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                break;
            }
            catch (RpcException ex)
            {
                Console.Error.WriteLine($"stream lost: {ex.StatusCode} - {ex.Status.Detail}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"stream lost: {ex.GetType().Name}: {ex.Message}");
            }

            if (once)
                break;

            try
            {
                await Task.Delay(RetryDelay, stopping.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            Console.Error.WriteLine("subscribing again...");
        }

        return 0;
    }

    private static async Task ListenAsync(
        Contract.Broker.BrokerClient client,
        string topic,
        CancellationToken cancellationToken)
    {
        using var call = client.Subscribe(
            new Contract.SubscribeRequest { Topic = topic },
            cancellationToken: cancellationToken);

        await foreach (var message in call.ResponseStream.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            Console.WriteLine($"[{message.Topic}] {message.Sender}: {message.Body}");
        }
    }
}

using Grpc.Core;
using Grpc.Net.Client;
using Contract = global::MessageBroker.Contracts;

namespace MessageBroker.Grpc.Publisher;

internal static class Program
{
    private const string Usage = """
        publisher-grpc <broker-url> <topic> <name> [--token <token>]

          publisher-grpc http://localhost:7070 grades teacher
          publisher-grpc http://192.168.1.7:7070 grades teacher --token t-teacher

        Then type a line and press Enter to publish it.
        """;

    private static async Task<int> Main(string[] args)
    {
        if (args.Length < 3 || args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine(Usage);
            return args.Length < 3 ? 2 : 0;
        }

        var brokerUrl = args[0].TrimEnd('/');
        var topic = args[1];
        var sender = args[2];
        string? token = null;

        for (var i = 3; i < args.Length; i++)
        {
            if (args[i] == "--token" && i + 1 < args.Length)
                token = args[++i];
            else
            {
                Console.Error.WriteLine($"unknown argument '{args[i]}'");
                Console.Error.WriteLine(Usage);
                return 2;
            }
        }

        using var channel = GrpcChannel.ForAddress(brokerUrl);
        var client = new Contract.Broker.BrokerClient(channel);

        var metadata = new Metadata();
        if (token is not null)
            metadata.Add("authorization", $"Bearer {token}");

        Console.WriteLine($"publishing to {brokerUrl} on '{topic}' as '{sender}'. Type a message and press Enter.");

        string? line;
        while ((line = Console.ReadLine()) is not null)
        {
            if (line.Length == 0)
                continue;

            await PublishAsync(client, metadata, topic, sender, line).ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task PublishAsync(
        Contract.Broker.BrokerClient client,
        Metadata metadata,
        string topic,
        string sender,
        string body)
    {
        var request = new Contract.PublishRequest { Topic = topic, Sender = sender, Body = body };

        try
        {
            var reply = await client.PublishAsync(request, metadata).ConfigureAwait(false);
            Console.WriteLine($"  accepted: id {reply.Message.Id} at {reply.Message.Time.ToDateTimeOffset():HH:mm:ss}");
        }
        catch (RpcException ex)
        {
            Console.Error.WriteLine($"  refused: {ex.StatusCode} - {ex.Status.Detail}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"  not sent: {ex.GetType().Name}: {ex.Message}");
        }
    }
}

using MessageBroker.Core;

namespace MessageBroker.Grpc.Broker;

public sealed class GrpcBrokerOptions
{
    public int Port { get; private set; } = 7070;
    public bool LocalOnly { get; private set; }
    public string DataDirectory { get; private set; } = "data";
    public string TokensFile { get; private set; } = Path.Combine("config", "tokens.json");
    public string LogFile { get; private set; } = "broker-grpc.log";

    public const string Usage = """
        broker-grpc [options]

          --port <number>    the port to listen on                 (default 7070)
          --local            listen on localhost only              (default: every address)
          --data <folder>    where the topics are kept             (default data)
          --tokens <file>    publisher tokens, Task 3              (default config/tokens.json)
          --log <file>       log file                              (default broker-grpc.log)

        The broker speaks gRPC over HTTP/2 without TLS (h2c), so clients use http:// addresses.
        """;

    public BrokerOptions ToCoreOptions() => new()
    {
        DataDirectory = DataDirectory,
        TokensFile = TokensFile,
        LogFile = LogFile
    };

    public static GrpcBrokerOptions Parse(string[] args)
    {
        var options = new GrpcBrokerOptions();

        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i];
            switch (name)
            {
                case "--port":
                    options.Port = int.Parse(Next(args, ref i, name));
                    break;
                case "--local":
                    options.LocalOnly = true;
                    break;
                case "--data":
                    options.DataDirectory = Next(args, ref i, name);
                    break;
                case "--tokens":
                    options.TokensFile = Next(args, ref i, name);
                    break;
                case "--log":
                    options.LogFile = Next(args, ref i, name);
                    break;
                default:
                    throw new ArgumentException($"unknown argument '{name}'");
            }
        }

        return options;
    }

    private static string Next(string[] args, ref int i, string name)
    {
        if (i + 1 >= args.Length)
            throw new ArgumentException($"{name} needs a value");
        return args[++i];
    }
}

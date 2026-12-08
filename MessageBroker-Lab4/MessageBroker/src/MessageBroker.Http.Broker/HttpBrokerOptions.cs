using MessageBroker.Core;

namespace MessageBroker.Http.Broker;

public sealed class HttpBrokerOptions
{
    public string Prefix { get; private set; } = "http://+:8080/";
    public string DataDirectory { get; private set; } = "data";
    public string TokensFile { get; private set; } = Path.Combine("config", "tokens.json");
    public string LogFile { get; private set; } = "broker-http.log";
    public TimeSpan Heartbeat { get; private set; } = TimeSpan.FromSeconds(15);

    public const string Usage = """
        broker-http [options]

          --prefix <url>     where to listen, HttpListener style  (default http://+:8080/)
                             use http://localhost:8080/ when you may not reserve the port
          --data <folder>    where the topics are kept            (default data)
          --tokens <file>    publisher tokens, Task 3             (default config/tokens.json)
          --log <file>       log file                             (default broker-http.log)
          --heartbeat <s>    seconds between keep-alive newlines  (default 15, 0 = off)
        """;

    public BrokerOptions ToCoreOptions() => new()
    {
        DataDirectory = DataDirectory,
        TokensFile = TokensFile,
        LogFile = LogFile
    };

    public static HttpBrokerOptions Parse(string[] args)
    {
        var options = new HttpBrokerOptions();

        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i];
            switch (name)
            {
                case "--prefix":
                    options.Prefix = Normalise(Next(args, ref i, name));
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
                case "--heartbeat":
                    var seconds = int.Parse(Next(args, ref i, name));
                    options.Heartbeat = TimeSpan.FromSeconds(Math.Max(0, seconds));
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

    private static string Normalise(string prefix) =>
        prefix.EndsWith('/') ? prefix : prefix + "/";
}

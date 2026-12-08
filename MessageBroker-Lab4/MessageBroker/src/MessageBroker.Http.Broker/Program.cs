using MessageBroker.Core;

namespace MessageBroker.Http.Broker;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine(HttpBrokerOptions.Usage);
            return 0;
        }

        HttpBrokerOptions options;
        try
        {
            options = HttpBrokerOptions.Parse(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"bad arguments: {ex.Message}");
            Console.Error.WriteLine();
            Console.Error.WriteLine(HttpBrokerOptions.Usage);
            return 2;
        }

        using var log = new BrokerLog(options.LogFile);
        log.Info("broker (HTTP) starting");

        await using var core = BrokerCore.Start(options.ToCoreOptions(), log);
        await using var server = new HttpBrokerServer(core, options);

        using var stopping = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            log.Info("stop requested (Ctrl+C)");
            stopping.Cancel();
        };

        try
        {
            await server.RunAsync(stopping.Token);
        }
        catch (Exception ex)
        {
            log.Error("the broker stopped because of an unexpected failure", ex);
            return 1;
        }

        log.Info("broker (HTTP) stopped");
        return 0;
    }
}

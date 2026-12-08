using MessageBroker.Core;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace MessageBroker.Grpc.Broker;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine(GrpcBrokerOptions.Usage);
            return 0;
        }

        GrpcBrokerOptions options;
        try
        {
            options = GrpcBrokerOptions.Parse(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"bad arguments: {ex.Message}");
            Console.Error.WriteLine();
            Console.Error.WriteLine(GrpcBrokerOptions.Usage);
            return 2;
        }

        using var log = new BrokerLog(options.LogFile);
        log.Info("broker (gRPC) starting");

        await using var core = BrokerCore.Start(options.ToCoreOptions(), log);

        var builder = WebApplication.CreateBuilder();

        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            void Configure(ListenOptions listen) => listen.Protocols = HttpProtocols.Http2;

            if (options.LocalOnly)
                kestrel.ListenLocalhost(options.Port, Configure);
            else
                kestrel.ListenAnyIP(options.Port, Configure);
        });

        builder.Services.AddSingleton(core);
        builder.Services.AddSingleton(log);

        builder.Services.AddGrpc(grpc =>
        {
            grpc.Interceptors.Add<LoggingAuthInterceptor>();
            grpc.EnableDetailedErrors = false;
        });

        var app = builder.Build();
        app.MapGrpcService<BrokerService>();

        log.Info($"listening on http://{(options.LocalOnly ? "localhost" : "0.0.0.0")}:{options.Port} (gRPC, h2c)");

        try
        {
            await app.RunAsync();
        }
        catch (Exception ex)
        {
            log.Error("the broker stopped because of an unexpected failure", ex);
            return 1;
        }

        log.Info("broker (gRPC) stopped");
        return 0;
    }
}

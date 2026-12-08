using System.Globalization;
using System.Text;

namespace MessageBroker.Core;

public sealed class BrokerLog : IDisposable
{
    private readonly object _gate = new();
    private readonly StreamWriter? _file;
    private bool _disposed;

    public BrokerLog(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var full = Path.GetFullPath(path);
            var dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            _file = new StreamWriter(new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.Read),
                                    new UTF8Encoding(false))
            {
                AutoFlush = true
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"log file unavailable ({ex.Message}); logging to the console only");
        }
    }

    public void Request(string client, string what, string? topic, long? id, string result) =>
        Write("REQUEST", client, what, topic, id, result);

    public void Delivery(string client, string topic, long id, string result) =>
        Write("DELIVERY", client, "deliver", topic, id, result);

    public void Subscription(string client, string topic, string result) =>
        Write("SUBSCRIBE", client, "stream", topic, null, result);

    public void Info(string text) => Write("INFO", "-", "-", null, null, text);

    public void Error(string text, Exception? ex = null) =>
        Write("ERROR", "-", "-", null, null, ex is null ? text : $"{text}: {ex.GetType().Name}: {ex.Message}");

    private void Write(string kind, string client, string what, string? topic, long? id, string result)
    {
        var line = string.Join(" | ",
            DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture),
            kind.PadRight(9),
            client,
            what,
            $"topic={topic ?? "-"}",
            $"id={(id?.ToString(CultureInfo.InvariantCulture) ?? "-")}",
            result);

        lock (_gate)
        {
            if (_disposed)
                return;
            Console.WriteLine(line);
            _file?.WriteLine(line);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _file?.Dispose();
        }
    }
}

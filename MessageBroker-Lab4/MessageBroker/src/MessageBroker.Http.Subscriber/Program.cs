using System.Text.Json;

namespace MessageBroker.Http.Subscriber;

internal static class Program
{
    private const string Usage = """
        subscriber-http <broker-url> <topic> [--once]

          subscriber-http http://localhost:8080 grades
          subscriber-http http://192.168.1.7:8080 news --once

        --once stops when the connection ends instead of waiting for the broker to come back.
        """;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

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

        var url = $"{brokerUrl}/topics/{Uri.EscapeDataString(topic)}/stream";

        using var stopping = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stopping.Cancel();
        };

        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        Console.WriteLine($"subscribed to '{topic}' at {url}");

        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(http, url, stopping.Token).ConfigureAwait(false);
                Console.Error.WriteLine("the broker closed the stream");
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"connection lost: {ex.GetType().Name}: {ex.Message}");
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

    private static async Task ListenAsync(HttpClient http, string url, CancellationToken cancellationToken)
    {
        using var response = await http
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException($"{(int)response.StatusCode} {response.ReasonPhrase}: {text}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream);

        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
                return;
            if (line.Length == 0)
                continue;

            Show(line);
        }
    }

    private static void Show(string line)
    {
        try
        {
            var message = JsonSerializer.Deserialize<MessageDto>(line, Json);
            if (message is null)
                return;
            Console.WriteLine($"[{message.Topic}] {message.Sender}: {message.Body}");
        }
        catch (JsonException)
        {
            Console.Error.WriteLine($"  (could not read a line from the broker: {line})");
        }
    }

    public sealed class MessageDto
    {
        public long Id { get; set; }
        public string? Topic { get; set; }
        public string? Sender { get; set; }
        public string? Body { get; set; }
        public DateTimeOffset Time { get; set; }
    }
}

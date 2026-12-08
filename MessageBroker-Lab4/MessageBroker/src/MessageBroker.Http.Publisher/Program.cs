using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MessageBroker.Http.Publisher;

internal static class Program
{
    private const string Usage = """
        publisher-http <broker-url> <topic> <name> [--token <token>]

          publisher-http http://localhost:8080 grades teacher
          publisher-http http://192.168.1.7:8080 grades teacher --token t-teacher

        Then type a line and press Enter to publish it. Ctrl+C or an empty end of input stops.
        """;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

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

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        if (token is not null)
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var url = $"{brokerUrl}/topics/{Uri.EscapeDataString(topic)}/messages";
        Console.WriteLine($"publishing to {url} as '{sender}'. Type a message and press Enter.");

        string? line;
        while ((line = Console.ReadLine()) is not null)
        {
            if (line.Length == 0)
                continue;

            await PublishAsync(http, url, sender, line).ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task PublishAsync(HttpClient http, string url, string sender, string body)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(url, new PublishRequest(sender, body), Json)
                                           .ConfigureAwait(false);

            var payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Accepted)
            {
                var message = JsonSerializer.Deserialize<MessageDto>(payload, Json);
                Console.WriteLine($"  accepted: id {message?.Id} at {message?.Time:HH:mm:ss}");
                return;
            }

            var error = TryReadError(payload);
            Console.Error.WriteLine($"  refused: {(int)response.StatusCode} {response.ReasonPhrase}" +
                                    (error is null ? "" : $" - {error}"));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"  not sent: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string? TryReadError(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize<ErrorDto>(payload, Json)?.Error;
        }
        catch (JsonException)
        {
            return string.IsNullOrWhiteSpace(payload) ? null : payload;
        }
    }

    public sealed record PublishRequest(
        [property: JsonPropertyName("sender")] string Sender,
        [property: JsonPropertyName("body")] string Body);

    public sealed class MessageDto
    {
        public long Id { get; set; }
        public string? Topic { get; set; }
        public string? Sender { get; set; }
        public string? Body { get; set; }
        public DateTimeOffset Time { get; set; }
    }

    public sealed class ErrorDto
    {
        public int Status { get; set; }
        public string? Error { get; set; }
    }
}

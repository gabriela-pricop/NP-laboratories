using System.Text.Json;
using System.Text.Json.Serialization;
using MessageBroker.Core;

namespace MessageBroker.Http.Broker;

public static class Wire
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    public sealed class PublishRequest
    {
        public string? Sender { get; set; }
        public string? Body { get; set; }
    }

    public sealed class MessageDto
    {
        public long Id { get; set; }
        public string Topic { get; set; } = "";
        public string Sender { get; set; } = "";
        public string Body { get; set; } = "";
        public DateTimeOffset Time { get; set; }

        public static MessageDto From(Message m) => new()
        {
            Id = m.Id,
            Topic = m.Topic,
            Sender = m.Sender,
            Body = m.Body,
            Time = m.Time
        };
    }

    public sealed class TopicDto
    {
        public string Topic { get; set; } = "";
        public int Messages { get; set; }
        public long NextId { get; set; }
        public int Subscribers { get; set; }
    }

    public sealed class TopicListDto
    {
        public List<TopicDto> Topics { get; set; } = new();
    }

    public sealed class ErrorDto
    {
        public int Status { get; set; }
        public string Error { get; set; } = "";
    }
}

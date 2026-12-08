using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MessageBroker.Core;

public sealed class MessageStore
{
    private const string TempSuffix = ".tmp";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false
    };

    private readonly string _directory;
    private readonly BrokerLog _log;

    public MessageStore(string directory, BrokerLog log)
    {
        _directory = Path.GetFullPath(directory);
        _log = log;
        Directory.CreateDirectory(_directory);
    }

    public string DataDirectory => _directory;

    public Dictionary<string, TopicState> LoadAll()
    {
        var topics = new Dictionary<string, TopicState>(StringComparer.Ordinal);

        foreach (var stray in Directory.EnumerateFiles(_directory, "*.json" + TempSuffix))
        {
            try
            {
                File.Delete(stray);
                _log.Info($"dropped an unfinished save: {Path.GetFileName(stray)}");
            }
            catch (Exception ex)
            {
                _log.Error($"could not drop {Path.GetFileName(stray)}", ex);
            }
        }

        foreach (var path in Directory.EnumerateFiles(_directory, "*.json"))
        {
            var topic = Path.GetFileNameWithoutExtension(path);
            if (!Validation.IsValidTopic(topic))
            {
                _log.Error($"ignoring {Path.GetFileName(path)}: not a valid topic name");
                continue;
            }

            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                var file = JsonSerializer.Deserialize<TopicFile>(json, JsonOptions)
                           ?? throw new InvalidDataException("empty file");

                var messages = (file.Messages ?? new List<StoredMessage>())
                    .Select(m => new Message(m.Id, topic, m.Sender ?? "", m.Body ?? "", m.Time))
                    .OrderBy(m => m.Id)
                    .ToList();

                var nextId = Math.Max(file.NextId, messages.Count == 0 ? 1 : messages[^1].Id + 1);
                topics[topic] = new TopicState(topic, nextId, messages);
                _log.Info($"loaded topic '{topic}': {messages.Count} message(s), next id {nextId}");
            }
            catch (Exception ex)
            {
                var aside = path + ".corrupt";
                try
                {
                    File.Move(path, aside, overwrite: true);
                }
                catch
                {
                }
                _log.Error($"could not read {Path.GetFileName(path)}, moved it aside", ex);
            }
        }

        return topics;
    }

    public void Save(string topic, long nextId, IReadOnlyList<Message> messages)
    {
        var finalPath = Path.Combine(_directory, topic + ".json");
        var tempPath = finalPath + TempSuffix;

        var file = new TopicFile
        {
            Topic = topic,
            NextId = nextId,
            Messages = messages
                .Select(m => new StoredMessage { Id = m.Id, Sender = m.Sender, Body = m.Body, Time = m.Time })
                .ToList()
        };

        var bytes = JsonSerializer.SerializeToUtf8Bytes(file, JsonOptions);

        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(flushToDisk: true);
        }

        File.Move(tempPath, finalPath, overwrite: true);
    }

    public sealed class TopicFile
    {
        public string? Topic { get; set; }
        public long NextId { get; set; } = 1;
        public List<StoredMessage>? Messages { get; set; }
    }

    public sealed class StoredMessage
    {
        public long Id { get; set; }
        public string? Sender { get; set; }
        public string? Body { get; set; }
        public DateTimeOffset Time { get; set; }
    }
}

using System.Net;
using System.Text;
using System.Text.Json;
using MessageBroker.Core;

namespace MessageBroker.Http.Broker;

public sealed class HttpBrokerServer : IAsyncDisposable
{
    private const int MaxRequestBodyBytes = 64 * 1024;

    private readonly HttpListener _listener = new();
    private readonly BrokerCore _core;
    private readonly HttpBrokerOptions _options;
    private readonly BrokerLog _log;
    private int _subscriberNumber;

    public HttpBrokerServer(BrokerCore core, HttpBrokerOptions options)
    {
        _core = core;
        _options = options;
        _log = core.Log;
        _listener.Prefixes.Add(options.Prefix);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        StartListener();
        _log.Info($"listening on {string.Join(", ", _listener.Prefixes)}");

        while (!cancellationToken.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested || !_listener.IsListening)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.Error("could not accept a request", ex);
                continue;
            }

            _ = Task.Run(() => HandleAsync(context, cancellationToken), CancellationToken.None);
        }
    }

    private void StartListener()
    {
        try
        {
            _listener.Start();
        }
        catch (HttpListenerException ex)
        {
            _log.Error($"could not listen on {_options.Prefix}", ex);

            var port = new Uri(_options.Prefix.Replace("+", "localhost").Replace("*", "localhost")).Port;
            var fallback = $"http://localhost:{port}/";
            _listener.Prefixes.Clear();
            _listener.Prefixes.Add(fallback);
            _listener.Start();
            _log.Info($"fell back to {fallback} (this computer only). " +
                      "To accept clients from other computers, run as administrator or reserve the prefix: " +
                      $"netsh http add urlacl url={_options.Prefix} user=Everyone");
        }
    }

    private async Task HandleAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var request = context.Request;
        var client = request.RemoteEndPoint?.ToString() ?? "unknown";
        var what = $"{request.HttpMethod} {request.Url?.AbsolutePath}";

        try
        {
            var segments = (request.Url?.AbsolutePath ?? "/")
                .Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (segments is ["topics"])
            {
                if (request.HttpMethod != "GET")
                {
                    await RefuseAsync(context, client, what, null, HttpStatusCode.MethodNotAllowed,
                        "use GET /topics", r => r.Headers["Allow"] = "GET").ConfigureAwait(false);
                    return;
                }
                await HandleListTopicsAsync(context, client, what).ConfigureAwait(false);
                return;
            }

            if (segments is ["topics", var postTopic, "messages"])
            {
                if (request.HttpMethod != "POST")
                {
                    await RefuseAsync(context, client, what, postTopic, HttpStatusCode.MethodNotAllowed,
                        "use POST to publish", r => r.Headers["Allow"] = "POST").ConfigureAwait(false);
                    return;
                }
                await HandlePublishAsync(context, client, what, postTopic).ConfigureAwait(false);
                return;
            }

            if (segments is ["topics", var streamTopic, "stream"])
            {
                if (request.HttpMethod != "GET")
                {
                    await RefuseAsync(context, client, what, streamTopic, HttpStatusCode.MethodNotAllowed,
                        "use GET to subscribe", r => r.Headers["Allow"] = "GET").ConfigureAwait(false);
                    return;
                }
                await HandleStreamAsync(context, client, what, streamTopic, cancellationToken).ConfigureAwait(false);
                return;
            }

            await RefuseAsync(context, client, what, null, HttpStatusCode.NotFound,
                "no such path; see POST /topics/{topic}/messages, GET /topics/{topic}/stream, GET /topics")
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Error($"unhandled failure while serving {what} for {client}", ex);
            try
            {
                await RefuseAsync(context, client, what, null, HttpStatusCode.InternalServerError,
                    "the broker could not handle this request").ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    private async Task HandlePublishAsync(HttpListenerContext context, string client, string what, string topic)
    {
        if (!Validation.IsValidTopic(topic))
        {
            await RefuseAsync(context, client, what, topic, HttpStatusCode.BadRequest,
                "that is not a valid topic name").ConfigureAwait(false);
            return;
        }

        var auth = _core.Tokens.Authorize(context.Request.Headers["Authorization"], topic);
        switch (auth.Decision)
        {
            case AuthDecision.Unauthenticated:
                await RefuseAsync(context, client, what, topic, HttpStatusCode.Unauthorized, auth.Reason,
                    r => r.Headers["WWW-Authenticate"] = "Bearer").ConfigureAwait(false);
                return;
            case AuthDecision.Forbidden:
                await RefuseAsync(context, client, what, topic, HttpStatusCode.Forbidden,
                    $"publisher '{auth.PublisherName}' may not publish to '{topic}'").ConfigureAwait(false);
                return;
        }

        var raw = await ReadBodyAsync(context.Request).ConfigureAwait(false);
        if (raw is null)
        {
            await RefuseAsync(context, client, what, topic, HttpStatusCode.RequestEntityTooLarge,
                $"the body must be at most {MaxRequestBodyBytes} bytes").ConfigureAwait(false);
            return;
        }

        Wire.PublishRequest? body;
        try
        {
            body = JsonSerializer.Deserialize<Wire.PublishRequest>(raw, Wire.Options);
        }
        catch (JsonException ex)
        {
            await RefuseAsync(context, client, what, topic, HttpStatusCode.BadRequest,
                $"the body is not valid JSON: {ex.Message}").ConfigureAwait(false);
            return;
        }

        if (body is null)
        {
            await RefuseAsync(context, client, what, topic, HttpStatusCode.BadRequest,
                "a JSON body with sender and body is required").ConfigureAwait(false);
            return;
        }

        var problem = Validation.ValidatePublish(topic, body.Sender, body.Body);
        if (problem is not null)
        {
            await RefuseAsync(context, client, what, topic, HttpStatusCode.BadRequest, problem).ConfigureAwait(false);
            return;
        }

        var message = _core.Publish(topic, body.Sender!, body.Body!);

        await WriteJsonAsync(context, HttpStatusCode.Accepted, Wire.MessageDto.From(message)).ConfigureAwait(false);
        _log.Request(client, what, topic, message.Id, $"202 Accepted (publisher {auth.PublisherName})");
    }

    private async Task HandleStreamAsync(
        HttpListenerContext context,
        string client,
        string what,
        string topic,
        CancellationToken cancellationToken)
    {
        if (!Validation.IsValidTopic(topic))
        {
            await RefuseAsync(context, client, what, topic, HttpStatusCode.BadRequest,
                "that is not a valid topic name").ConfigureAwait(false);
            return;
        }

        var id = $"sub#{Interlocked.Increment(ref _subscriberNumber)}";
        var sink = new HttpSubscriberSink(id, context);
        sink.Begin();

        _core.Subscriptions.Add(topic, sink);
        _log.Request(client, what, topic, null, "200 OK (stream open)");
        _log.Subscription(sink.Client, topic, "subscribed");

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (_options.Heartbeat <= TimeSpan.Zero)
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await Task.Delay(_options.Heartbeat, cancellationToken).ConfigureAwait(false);
                    await sink.HeartbeatAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log.Subscription(sink.Client, topic, $"connection lost ({ex.GetType().Name})");
        }
        finally
        {
            _core.Subscriptions.Remove(topic, sink.Id);
            sink.Dispose();
            _log.Subscription(sink.Client, topic, "forgotten");
        }
    }

    private async Task HandleListTopicsAsync(HttpListenerContext context, string client, string what)
    {
        var payload = new Wire.TopicListDto
        {
            Topics = _core.ListTopics()
                .Select(t => new Wire.TopicDto
                {
                    Topic = t.Topic,
                    Messages = t.Messages,
                    NextId = t.NextId,
                    Subscribers = t.Subscribers
                })
                .ToList()
        };

        await WriteJsonAsync(context, HttpStatusCode.OK, payload).ConfigureAwait(false);
        _log.Request(client, what, null, null, $"200 OK ({payload.Topics.Count} topic(s))");
    }

    private static async Task<string?> ReadBodyAsync(HttpListenerRequest request)
    {
        if (request.ContentLength64 > MaxRequestBodyBytes)
            return null;

        using var buffered = new MemoryStream();
        var chunk = new byte[8 * 1024];
        int read;
        while ((read = await request.InputStream.ReadAsync(chunk).ConfigureAwait(false)) > 0)
        {
            if (buffered.Length + read > MaxRequestBodyBytes)
                return null;
            buffered.Write(chunk, 0, read);
        }

        var encoding = request.ContentEncoding ?? Encoding.UTF8;
        return encoding.GetString(buffered.ToArray());
    }

    private static async Task WriteJsonAsync(
        HttpListenerContext context,
        HttpStatusCode status,
        object payload,
        Action<HttpListenerResponse>? extraHeaders = null)
    {
        var response = context.Response;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, payload.GetType(), Wire.Options);

        response.StatusCode = (int)status;
        response.StatusDescription = Reason(status);
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        extraHeaders?.Invoke(response);

        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        response.Close();
    }

    private async Task RefuseAsync(
        HttpListenerContext context,
        string client,
        string what,
        string? topic,
        HttpStatusCode status,
        string reason,
        Action<HttpListenerResponse>? extraHeaders = null)
    {
        var payload = new Wire.ErrorDto { Status = (int)status, Error = reason };
        await WriteJsonAsync(context, status, payload, extraHeaders).ConfigureAwait(false);
        _log.Request(client, what, topic, null, $"{(int)status} {Reason(status)}: {reason}");
    }

    private static string Reason(HttpStatusCode status) => status switch
    {
        HttpStatusCode.OK => "OK",
        HttpStatusCode.Accepted => "Accepted",
        HttpStatusCode.BadRequest => "Bad Request",
        HttpStatusCode.Unauthorized => "Unauthorized",
        HttpStatusCode.Forbidden => "Forbidden",
        HttpStatusCode.NotFound => "Not Found",
        HttpStatusCode.MethodNotAllowed => "Method Not Allowed",
        HttpStatusCode.RequestEntityTooLarge => "Payload Too Large",
        HttpStatusCode.InternalServerError => "Internal Server Error",
        _ => status.ToString()
    };

    public ValueTask DisposeAsync()
    {
        try
        {
            if (_listener.IsListening)
                _listener.Stop();
            _listener.Close();
        }
        catch
        {
        }
        return ValueTask.CompletedTask;
    }
}

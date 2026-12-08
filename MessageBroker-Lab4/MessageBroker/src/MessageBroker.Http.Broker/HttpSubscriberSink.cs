using System.Net;
using System.Text.Json;
using MessageBroker.Core;

namespace MessageBroker.Http.Broker;

public sealed class HttpSubscriberSink : ISubscriberSink
{
    private static readonly byte[] Newline = "\n"u8.ToArray();

    private readonly HttpListenerResponse _response;
    private readonly Stream _output;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private volatile bool _closed;

    public HttpSubscriberSink(string id, HttpListenerContext context)
    {
        Id = id;
        Client = $"{id} {context.Request.RemoteEndPoint}";
        _response = context.Response;
        _output = _response.OutputStream;
    }

    public string Id { get; }
    public string Client { get; }

    public void Begin()
    {
        _response.StatusCode = (int)HttpStatusCode.OK;
        _response.StatusDescription = "OK";
        _response.ContentType = "application/x-ndjson; charset=utf-8";
        _response.SendChunked = true;
        _response.KeepAlive = true;
        _response.Headers["Cache-Control"] = "no-cache, no-store";
        _response.Headers["X-Accel-Buffering"] = "no";
    }

    public async Task WriteAsync(Message message, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(Wire.MessageDto.From(message), Wire.Options);
        await WriteRawAsync(json, cancellationToken).ConfigureAwait(false);
    }

    public Task HeartbeatAsync(CancellationToken cancellationToken) =>
        WriteRawAsync(Array.Empty<byte>(), cancellationToken);

    private async Task WriteRawAsync(byte[] payload, CancellationToken cancellationToken)
    {
        if (_closed)
            throw new ObjectDisposedException(nameof(HttpSubscriberSink));

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (payload.Length > 0)
                await _output.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await _output.WriteAsync(Newline, cancellationToken).ConfigureAwait(false);
            await _output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public void Dispose()
    {
        if (_closed)
            return;
        _closed = true;

        try { _response.Abort(); } catch { }
    }
}

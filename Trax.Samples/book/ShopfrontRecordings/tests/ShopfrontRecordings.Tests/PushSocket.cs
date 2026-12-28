using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;

namespace ShopfrontRecordings;

// One screen's socket to the hub, as the storefront's generated client opens it: graphql-ws's
// graphql-transport-ws protocol, the token sent when it opens, and each subscription sent by its
// persisted id. Every message a subscription receives goes to the callback it was opened with.
internal sealed class PushSocket : IAsyncDisposable
{
    private readonly WebSocket _socket;
    private readonly ConcurrentDictionary<string, Action<JsonElement>> _sinks = new(
        StringComparer.Ordinal
    );
    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Task _reading = Task.CompletedTask;
    private int _next;

    private PushSocket(WebSocket socket) => _socket = socket;

    // What the hub sent that was not a push: a refused subscription or a closed socket.
    public ConcurrentQueue<string> Problems { get; } = new();

    public static async Task<PushSocket> Open(TestServer hub, string token)
    {
        var client = hub.CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        var socket = await client
            .ConnectAsync(new Uri("ws://localhost/trax/graphql"), CancellationToken.None)
            .ConfigureAwait(false);
        var push = new PushSocket(socket);
        await push.SendJson(new { type = "connection_init", payload = new { authToken = token } })
            .ConfigureAwait(false);
        var ack = await push.Receive().ConfigureAwait(false);
        if (
            ack is not { } message
            || !string.Equals(TypeOf(message), "connection_ack", StringComparison.Ordinal)
        )
            throw new InvalidOperationException($"The hub did not accept the socket: {ack}");
        push._reading = push.ReadAll();
        return push;
    }

    // Subscribes; returns the subscription's id, for Complete.
    public async Task<string> Subscribe(
        string persistedId,
        object variables,
        Action<JsonElement> next
    )
    {
        var id = Interlocked.Increment(ref _next).ToString(CultureInfo.InvariantCulture);
        _sinks[id] = next;
        await SendJson(
                new
                {
                    id,
                    type = "subscribe",
                    payload = new { id = persistedId, variables },
                }
            )
            .ConfigureAwait(false);
        return id;
    }

    public async Task Complete(string id)
    {
        if (_sinks.TryRemove(id, out _) && _socket.State == WebSocketState.Open)
            await SendJson(new { id, type = "complete" }).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        _sinks.Clear();
        if (_socket.State == WebSocketState.Open)
            await _socket
                .CloseOutputAsync(
                    WebSocketCloseStatus.NormalClosure,
                    "done",
                    CancellationToken.None
                )
                .ConfigureAwait(false);
        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _reading.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The read was waiting when the socket was closed.
        }
        catch (WebSocketException)
        {
            // The hub dropped the socket first.
        }
        _socket.Dispose();
        _sending.Dispose();
        _stop.Dispose();
    }

    private async Task ReadAll()
    {
        while (await Receive().ConfigureAwait(false) is { } message)
        {
            var type = TypeOf(message);
            var id = message.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
            if (
                string.Equals(type, "next", StringComparison.Ordinal)
                && _sinks.TryGetValue(id, out var sink)
            )
                sink(message.GetProperty("payload"));
            else if (string.Equals(type, "ping", StringComparison.Ordinal))
                await SendJson(new { type = "pong" }).ConfigureAwait(false);
            else if (string.Equals(type, "error", StringComparison.Ordinal))
                Problems.Enqueue(message.GetRawText());
        }
    }

    private async Task<JsonElement?> Receive()
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await _socket
                .ReceiveAsync(chunk.AsMemory(), _stop.Token)
                .ConfigureAwait(false);
            if (read.MessageType == WebSocketMessageType.Close)
            {
                if (
                    _socket.CloseStatus is { } status
                    && status != WebSocketCloseStatus.NormalClosure
                )
                    Problems.Enqueue($"closed {status}: {_socket.CloseStatusDescription}");
                return null;
            }
            await buffer
                .WriteAsync(chunk.AsMemory(0, read.Count), _stop.Token)
                .ConfigureAwait(false);
            if (read.EndOfMessage)
                break;
        }
        using var document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }

    private async Task SendJson(object message)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
        await _sending.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await _socket
                .SendAsync(
                    bytes.AsMemory(),
                    WebSocketMessageType.Text,
                    endOfMessage: true,
                    CancellationToken.None
                )
                .ConfigureAwait(false);
        }
        finally
        {
            _sending.Release();
        }
    }

    private static string? TypeOf(JsonElement message) =>
        message.TryGetProperty("type", out var type) ? type.GetString() : null;
}

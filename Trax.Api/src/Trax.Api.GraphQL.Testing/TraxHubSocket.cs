using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;

namespace Trax.Api.GraphQL.Testing;

/// <summary>
/// A <c>graphql-transport-ws</c> client over a test server: it completes the handshake with a <c>connection_init</c>
/// payload, starts operations, and reads each operation's messages in order. A message for another operation is kept
/// until that operation is read, so one socket carries several subscriptions, and the server's pings are answered on
/// the way. It connects only to a <see cref="TestServer"/>, the host in the test process.
/// </summary>
/// <remarks>
/// Every wait is bounded, so a missing message fails the test instead of hanging it. Disposing it sends a close frame:
/// a test-server socket closed only on the client side leaves the server's read loop spinning.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/testing/graphql-testing">SDK reference</seealso>
public sealed class TraxHubSocket : IAsyncDisposable
{
    /// <summary>How long a read waits for a message, unless it says otherwise.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan ConnectDeadline = TimeSpan.FromSeconds(30);

    private readonly WebSocket _socket;
    private readonly List<JsonElement> _pending = [];
    private readonly byte[] _buffer = new byte[64 * 1024];

    private TraxHubSocket(WebSocket socket) => _socket = socket;

    /// <summary>The socket's state, for a test that expects the server to close it.</summary>
    public WebSocketState State => _socket.State;

    /// <summary>
    /// Connects to <paramref name="server"/>'s GraphQL endpoint at <paramref name="path"/> and completes the handshake
    /// with <paramref name="payload"/> as the <c>connection_init</c> payload: <c>new { authToken = jwt }</c> for a
    /// bearer token, <c>new { apiKey = key }</c> for a key, <c>new { }</c> for none.
    /// </summary>
    /// <exception cref="InvalidOperationException">The server does not acknowledge the connection.</exception>
    public static async Task<TraxHubSocket> ConnectAsync(
        TestServer server,
        object payload,
        string path = "/trax/graphql",
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrEmpty(path);
        var client = server.CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(ConnectDeadline);
        var address = new UriBuilder(new Uri(server.BaseAddress, path))
        {
            Scheme = string.Equals(server.BaseAddress.Scheme, "https", StringComparison.Ordinal)
                ? "wss"
                : "ws",
        }.Uri;
        var socket = await client.ConnectAsync(address, deadline.Token).ConfigureAwait(false);

        var connected = new TraxHubSocket(socket);
        try
        {
            await connected
                .SendAsync(new { type = "connection_init", payload })
                .ConfigureAwait(false);
            var ack = await connected
                .ReceiveAnyAsync(DefaultTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (!string.Equals(TypeOf(ack), "connection_ack", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "The server did not acknowledge the connection: " + ack.GetRawText()
                );
            return connected;
        }
        catch
        {
            await connected.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Starts the operation <paramref name="id"/> from a document: a subscription, a query or a mutation.</summary>
    public Task SubscribeAsync(string id, string query, object? variables = null) =>
        SendAsync(
            new
            {
                id,
                type = "subscribe",
                payload = variables is null ? (object)new { query } : new { query, variables },
            }
        );

    /// <summary>
    /// Starts the operation <paramref name="id"/> from the persisted document <paramref name="documentId"/>, as a
    /// generated client sends it.
    /// </summary>
    public Task SubscribePersistedAsync(string id, string documentId, object? variables = null) =>
        SendAsync(
            new
            {
                id,
                type = "subscribe",
                payload = variables is null
                    ? (object)new { id = documentId }
                    : new { id = documentId, variables },
            }
        );

    /// <summary>Ends the operation <paramref name="id"/> from the client side.</summary>
    public Task CompleteAsync(string id) => SendAsync(new { id, type = "complete" });

    /// <summary>
    /// Drops the socket without a close frame, as a client that crashes or loses its network does. The socket is
    /// unusable afterwards.
    /// </summary>
    public void Abort() => _socket.Abort();

    /// <summary>
    /// The next message for operation <paramref name="id"/> (<c>next</c>, <c>error</c> or <c>complete</c>), waiting at
    /// most <paramref name="timeout"/>, <see cref="DefaultTimeout"/> when null.
    /// </summary>
    /// <exception cref="OperationCanceledException">No message for the operation came in time.</exception>
    public async Task<JsonElement> NextAsync(string id, TimeSpan? timeout = null)
    {
        var kept = _pending.FindIndex(m => string.Equals(IdOf(m), id, StringComparison.Ordinal));
        if (kept >= 0)
        {
            var message = _pending[kept];
            _pending.RemoveAt(kept);
            return message;
        }

        using var deadline = new CancellationTokenSource(timeout ?? DefaultTimeout);
        while (true)
        {
            var message = await ReceiveAnyAsync(timeout ?? DefaultTimeout, deadline.Token)
                .ConfigureAwait(false);
            if (string.Equals(IdOf(message), id, StringComparison.Ordinal))
                return message;
            _pending.Add(message);
        }
    }

    /// <summary>
    /// The <c>payload.data</c> of the next <c>next</c> message for <paramref name="id"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The operation errored or completed instead, quoted.</exception>
    public async Task<JsonElement> NextDataAsync(string id, TimeSpan? timeout = null)
    {
        var message = await NextAsync(id, timeout).ConfigureAwait(false);
        if (
            !string.Equals(TypeOf(message), "next", StringComparison.Ordinal)
            || !message.TryGetProperty("payload", out var payload)
            || !payload.TryGetProperty("data", out var data)
            || data.ValueKind == JsonValueKind.Null
        )
            throw new InvalidOperationException(
                $"Expected data for operation {id}, got: {message.GetRawText()}"
            );
        return data;
    }

    /// <summary>
    /// The next message for <paramref name="id"/> if one arrives within <paramref name="window"/>, else null. Use it
    /// only to show that nothing more arrives after a later message was read, never as a wait for something.
    /// </summary>
    public async Task<JsonElement?> TryNextAsync(string id, TimeSpan window)
    {
        try
        {
            return await NextAsync(id, window).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Sends a message of the protocol as JSON.</summary>
    public Task SendAsync(object message) =>
        _socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(message),
            WebSocketMessageType.Text,
            endOfMessage: true,
            CancellationToken.None
        );

    // The next message of any operation, answering the server's pings on the way.
    private async Task<JsonElement> ReceiveAnyAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        while (true)
        {
            var text = await ReceiveTextAsync(deadline.Token).ConfigureAwait(false);
            if (text.Length == 0)
                continue;
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement.Clone();
            switch (TypeOf(root))
            {
                case "ping":
                    await SendAsync(new { type = "pong" }).ConfigureAwait(false);
                    continue;
                case "pong":
                    continue;
                default:
                    return root;
            }
        }
    }

    private async Task<string> ReceiveTextAsync(CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        var decoder = Encoding.UTF8.GetDecoder();
        var chars = new char[Encoding.UTF8.GetMaxCharCount(_buffer.Length)];
        WebSocketReceiveResult received;
        do
        {
            received = await _socket.ReceiveAsync(_buffer, cancellationToken).ConfigureAwait(false);
            if (received.MessageType == WebSocketMessageType.Close)
                throw new WebSocketException(
                    $"The server closed the socket ({received.CloseStatus}): {received.CloseStatusDescription}"
                );
            var count = decoder.GetChars(
                _buffer,
                0,
                received.Count,
                chars,
                0,
                received.EndOfMessage
            );
            text.Append(chars, 0, count);
        } while (!received.EndOfMessage);
        return text.ToString();
    }

    private static string? TypeOf(JsonElement message) =>
        message.TryGetProperty("type", out var type) ? type.GetString() : null;

    private static string? IdOf(JsonElement message) =>
        message.TryGetProperty("id", out var id) ? id.GetString() : null;

    /// <summary>Closes the socket with a close frame, so the server's read loop ends.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _socket
                    .CloseOutputAsync(
                        WebSocketCloseStatus.NormalClosure,
                        statusDescription: null,
                        timeout.Token
                    )
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { }
        }
        _socket.Dispose();
    }
}

using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Trax.Api.GraphQL.Testing;

namespace Trax.Api.StateMachine.E2E;

/// <summary>
/// Opens a <see cref="TraxHubSocket"/> to an <see cref="E2EHost"/>'s test server, authenticated with an API key in
/// <c>connection_init</c>.
/// </summary>
public static class GraphQLWs
{
    /// <summary>How long a test waits for a message it expects, unless it says otherwise.</summary>
    public static TimeSpan DefaultTimeout => TraxHubSocket.DefaultTimeout;

    /// <summary>
    /// Connects to <paramref name="host"/>'s GraphQL endpoint and completes the handshake, authenticating with
    /// <paramref name="apiKey"/> (anonymous when null). Throws when the server refuses the connection.
    /// </summary>
    public static Task<TraxHubSocket> ConnectAsync(
        IHost host,
        string? apiKey,
        CancellationToken cancellationToken = default
    ) =>
        ConnectWithPayloadAsync(
            host,
            apiKey is null ? new { } : (object)new { apiKey },
            cancellationToken
        );

    /// <summary>
    /// Connects and completes the handshake with <paramref name="payload"/> as the <c>connection_init</c> payload,
    /// for a scheme other than an API key (<c>new { authToken = jwt }</c>). Throws when the server refuses.
    /// </summary>
    public static Task<TraxHubSocket> ConnectWithPayloadAsync(
        IHost host,
        object payload,
        CancellationToken cancellationToken = default
    ) =>
        TraxHubSocket.ConnectAsync(
            host.GetTestServer(),
            payload,
            cancellationToken: cancellationToken
        );
}

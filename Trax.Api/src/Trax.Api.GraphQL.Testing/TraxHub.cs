using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;

namespace Trax.Api.GraphQL.Testing;

/// <summary>
/// A host under test, started in the test process from its <c>Program</c>, and its callers. Each caller signs in with a
/// token the app's own issuer mints, passed in as a delegate, so every request goes through the host's real
/// authentication: the hub adds no test scheme and accepts nothing the host would not.
/// <code>
/// await using var hub = new TraxHub&lt;Program&gt;(
///     (user, roles) =&gt; DevJwt.Mint(user, roles[0], TimeProvider.System),
///     host =&gt; host.UseEnvironment("Development"));
/// var ada = hub.As("ada", Roles.Customer);
/// </code>
/// </summary>
/// <typeparam name="TProgram">The host's entry point, as <see cref="WebApplicationFactory{TEntryPoint}"/> takes it.</typeparam>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/testing/graphql-testing">SDK reference</seealso>
public sealed class TraxHub<TProgram> : IAsyncDisposable
    where TProgram : class
{
    private readonly Func<string, IReadOnlyList<string>, string> _issue;
    private readonly WebApplicationFactory<TProgram> _factory;
    private readonly List<HttpClient> _clients = [];
    private readonly List<TraxHubSocket> _sockets = [];

    /// <summary>
    /// Prepares the host; it starts on first use. <paramref name="issue"/> mints a token for a user with roles, as the
    /// app's own issuer does; <paramref name="configure"/> sets the host up, its environment and settings.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The host's assembly references a <c>*.Testing</c> assembly: test support must not ship in a host.
    /// </exception>
    public TraxHub(
        Func<string, IReadOnlyList<string>, string> issue,
        Action<IWebHostBuilder>? configure = null
    )
    {
        ArgumentNullException.ThrowIfNull(issue);
        var testing = TestingReferences.Of(typeof(TProgram).Assembly);
        if (testing.Count > 0)
            throw new InvalidOperationException(
                $"The host {typeof(TProgram).Assembly.GetName().Name} references "
                    + string.Join(", ", testing)
                    + ". Test support must not ship in a host: move what uses it into the test project."
            );
        _issue = issue;
        _factory = new WebApplicationFactory<TProgram>().WithWebHostBuilder(host =>
            configure?.Invoke(host)
        );
    }

    /// <summary>The host's services.</summary>
    public IServiceProvider Services => _factory.Services;

    /// <summary>The host's test server.</summary>
    public TestServer Server => _factory.Server;

    /// <summary>
    /// A client signed in as <paramref name="user"/> with <paramref name="roles"/>: each request carries
    /// <c>Authorization: Bearer</c> and the token the issuer minted for them.
    /// </summary>
    public HttpClient As(string user, params string[] roles)
    {
        var client = Anonymous();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            Token(user, roles)
        );
        return client;
    }

    /// <summary>A client that signs in as no one.</summary>
    public HttpClient Anonymous()
    {
        var client = _factory.CreateClient();
        _clients.Add(client);
        return client;
    }

    /// <summary>
    /// A <c>graphql-transport-ws</c> socket to the host signed in as <paramref name="user"/> with
    /// <paramref name="roles"/>: the token goes in the connection's payload as <c>authToken</c>, as a page sends it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The host does not acknowledge the connection.</exception>
    public async Task<TraxHubSocket> ConnectAsync(string user, params string[] roles)
    {
        var socket = await TraxHubSocket
            .ConnectAsync(Server, new { authToken = Token(user, roles) })
            .ConfigureAwait(false);
        _sockets.Add(socket);
        return socket;
    }

    private string Token(string user, string[] roles)
    {
        ArgumentException.ThrowIfNullOrEmpty(user);
        ArgumentNullException.ThrowIfNull(roles);
        return _issue(user, roles);
    }

    /// <summary>Closes every socket and client it gave out, then stops the host.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var socket in _sockets)
            await socket.DisposeAsync().ConfigureAwait(false);
        foreach (var client in _clients)
            client.Dispose();
        await _factory.DisposeAsync().ConfigureAwait(false);
    }
}

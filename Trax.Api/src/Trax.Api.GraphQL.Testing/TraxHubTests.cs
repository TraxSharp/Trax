using Microsoft.AspNetCore.Hosting;
using NUnit.Framework;

namespace Trax.Api.GraphQL.Testing;

/// <summary>
/// An NUnit fixture for tests against a host: a fresh <see cref="TraxHub{TProgram}"/> for each test, stopped after it.
/// A subclass says how its app mints a token and, if it needs to, how the host is set up.
/// <code>
/// public class CheckoutTests : TraxHubTests&lt;Program&gt;
/// {
///     protected override string IssueToken(string user, IReadOnlyList&lt;string&gt; roles) =&gt;
///         DevJwt.Mint(user, roles[0], TimeProvider.System);
///
///     protected override void ConfigureHost(IWebHostBuilder host) =&gt; host.UseEnvironment("Development");
///
///     [Test]
///     public async Task Ada_starts_a_checkout() =&gt; await Hub.As("ada", Roles.Customer).PostAsJsonAsync(...);
/// }
/// </code>
/// </summary>
/// <typeparam name="TProgram">The host's entry point.</typeparam>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/testing/graphql-testing">SDK reference</seealso>
[TestFixture]
public abstract class TraxHubTests<TProgram>
    where TProgram : class
{
    private TraxHub<TProgram>? _hub;

    /// <summary>The host of the running test.</summary>
    /// <exception cref="InvalidOperationException">Read outside a test.</exception>
    protected TraxHub<TProgram> Hub =>
        _hub
        ?? throw new InvalidOperationException(
            "The hub exists only while a test runs, between its [SetUp] and [TearDown]."
        );

    /// <summary>A token for <paramref name="user"/> with <paramref name="roles"/>, as the app's own issuer mints it.</summary>
    protected abstract string IssueToken(string user, IReadOnlyList<string> roles);

    /// <summary>Sets the host up before it starts: its environment, its settings. Does nothing by default.</summary>
    protected virtual void ConfigureHost(IWebHostBuilder host) { }

    /// <summary>Prepares the test's host. It starts on first use, so a subclass's own [SetUp] runs before it.</summary>
    [SetUp]
    public void PrepareTheHub() => _hub = new TraxHub<TProgram>(IssueToken, ConfigureHost);

    /// <summary>Stops the test's host.</summary>
    [TearDown]
    public async Task StopTheHub()
    {
        if (_hub is not null)
            await _hub.DisposeAsync().ConfigureAwait(false);
        _hub = null;
    }
}

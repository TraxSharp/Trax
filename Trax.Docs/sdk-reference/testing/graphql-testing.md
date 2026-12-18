---
title: Trax.Api.GraphQL.Testing
description: "Reference for Trax.Api.GraphQL.Testing: TraxHub and TraxHubTests for host tests, TraxHubSocket, a train test's caller, and cross-schema guards."
type: reference
area: testing
package: Trax.Api.GraphQL.Testing
namespace: Trax.Api.GraphQL.Testing
source:
  - Trax.Api/src/Trax.Api.GraphQL.Testing/CrossSchemaGuards.cs
  - Trax.Api/src/Trax.Api.GraphQL.Testing/CrossSchemaGuardFixture.cs
  - Trax.Api/src/Trax.Api.GraphQL.Testing/TraxHub.cs
  - Trax.Api/src/Trax.Api.GraphQL.Testing/TraxHubTests.cs
  - Trax.Api/src/Trax.Api.GraphQL.Testing/TraxHubSocket.cs
  - Trax.Api/src/Trax.Api.GraphQL.Testing/TrainTestHostCaller.cs
parent: Testing
grand_parent: SDK Reference
nav_order: 4
---

# Trax.Api.GraphQL.Testing

Test support for a Trax host: a host under test whose callers sign in with the app's own issuer, a `graphql-transport-ws` socket to it, a caller for a train test, and the checkers for the cross-schema GraphQL pattern with an NUnit fixture that runs them. It depends on Trax.Core.Testing, Trax.Mediator.Testing, Trax.Api.GraphQL and Microsoft.AspNetCore.Mvc.Testing. Reference Microsoft.AspNetCore.Mvc.Testing in the test project as well, so its build targets copy the host's files beside the tests.

## Signatures

```csharp fragment
namespace Trax.Api.GraphQL.Testing;

public sealed class TraxHub<TProgram> : IAsyncDisposable where TProgram : class
{
    public TraxHub(Func<string, IReadOnlyList<string>, string> issue, Action<IWebHostBuilder>? configure = null);
    public IServiceProvider Services { get; }
    public TestServer Server { get; }
    public HttpClient As(string user, params string[] roles);
    public HttpClient Anonymous();
    public Task<TraxHubSocket> ConnectAsync(string user, params string[] roles);
    public ValueTask DisposeAsync();
}

[TestFixture]
public abstract class TraxHubTests<TProgram> where TProgram : class
{
    protected TraxHub<TProgram> Hub { get; }
    protected abstract string IssueToken(string user, IReadOnlyList<string> roles);
    protected virtual void ConfigureHost(IWebHostBuilder host);
    [SetUp] public void PrepareTheHub();
    [TearDown] public Task StopTheHub();
}

public sealed class TraxHubSocket : IAsyncDisposable
{
    public static readonly TimeSpan DefaultTimeout;
    public static Task<TraxHubSocket> ConnectAsync(TestServer server, object payload, string path = "/trax/graphql", CancellationToken cancellationToken = default);
    public WebSocketState State { get; }
    public Task SubscribeAsync(string id, string query, object? variables = null);
    public Task SubscribePersistedAsync(string id, string documentId, object? variables = null);
    public Task<JsonElement> NextAsync(string id, TimeSpan? timeout = null);
    public Task<JsonElement> NextDataAsync(string id, TimeSpan? timeout = null);
    public Task<JsonElement?> TryNextAsync(string id, TimeSpan window);
    public Task CompleteAsync(string id);
    public Task SendAsync(object message);
    public void Abort();
    public ValueTask DisposeAsync();
}

public static class TrainTestHostCaller
{
    public static TrainTestHostBuilder As(this TrainTestHostBuilder host, string user, params string[] roles);
    public static TrainTestHostBuilder As(this TrainTestHostBuilder host, TraxPrincipal principal, string scheme);
}

public static class CrossSchemaGuards
{
    public static GuardResult EdgeManifestIsValid(IReadOnlyList<CrossSchemaEdge> edges);
    public static GuardResult EdgeResolversUseLoader(ArchitectureGuardOptions options, string crossSchemaProjectSuffix = ".CrossSchema");
    public static GuardResult ExtensionResolversDeclareParentRequirements(ArchitectureGuardOptions options);
}

[TestFixture]
public abstract class CrossSchemaGuardFixture
{
    protected virtual ArchitectureGuardOptions Options { get; }
    protected virtual IReadOnlyList<CrossSchemaEdge> Edges { get; }
    protected virtual bool ExpectsCrossSchemaResolvers { get; }
    protected virtual bool ExpectsParentResolvers { get; }

    [Test] public void Cross_schema_edge_manifest_is_valid();
    [Test] public void Cross_schema_edge_resolvers_use_the_batched_loader();
    [Test] public void Extension_resolvers_declare_what_they_read_off_their_parent();

    protected static void AssertInspected(GuardResult result, bool expected, string what, string optOut, ArchitectureGuardOptions options);
}
```

## Members

### TraxHub

| Member | Description |
|--------|-------------|
| `TraxHub(issue, configure)` | Prepares the host `TProgram` starts, in the test process (`WebApplicationFactory<TProgram>`); it starts on first use. `issue` mints a token for a user and roles as the app's own issuer does, and `configure` sets the host up (`UseEnvironment`, `UseSetting`). Throws `InvalidOperationException` when the host's assembly references an assembly whose name ends in `.Testing`: test support must not ship in a host. |
| `As(user, roles)` | An `HttpClient` whose requests carry `Authorization: Bearer` and the token `issue` minted for the user. The host's own authentication reads it: the hub adds no scheme of its own and accepts nothing the host would not. |
| `Anonymous()` | An `HttpClient` that signs in as no one. |
| `ConnectAsync(user, roles)` | A `TraxHubSocket` signed in as the user: the token goes in the `connection_init` payload as `authToken`, as a page sends it. |
| `Services`, `Server` | The host's services and its `TestServer`. |
| `DisposeAsync()` | Closes every socket and client it gave out, then stops the host. |

### TraxHubTests

An NUnit fixture that gives each test a fresh `Hub` and stops it after. A subclass overrides `IssueToken` with its issuer and, when it needs to, `ConfigureHost`. The hub starts on first use, so a subclass's own `[SetUp]`, which NUnit runs after the base class's, can reset a database before it.

### TraxHubSocket

A `graphql-transport-ws` client that connects only to a `TestServer`. `ConnectAsync` completes the handshake with the payload given (`new { authToken = jwt }`, `new { apiKey = key }`, `new { }`) and throws `InvalidOperationException` when the server does not acknowledge it. `SubscribeAsync` starts an operation from a document and `SubscribePersistedAsync` from a persisted id. `NextAsync` returns the operation's next `next`, `error` or `complete` message; a message for another operation is kept until that one is read, and the server's pings are answered. `NextDataAsync` returns `payload.data` of a `next` and throws, quoting the message, otherwise. `TryNextAsync` returns null when nothing arrives within the window, for showing that nothing more came. Every wait is bounded, `DefaultTimeout` (15 seconds) unless given. Disposing it sends a close frame.

### A train's caller

`As(user, roles)` on a [TrainTestHost](/docs/sdk-reference/testing/mediator-testing) builder runs the host's trains as that user, signed in with Trax's JWT scheme, so the principal's id is `TraxJwt:{user}`, as a bearer token's is. The other overload takes a `TraxPrincipal` and a scheme name. The caller is registered once: `AddTraxPrincipalAccessor()` and a request whose user is the caller, so `TraxPrincipal`, `TraxCaller` and anything the app builds from them read it. `TraxCaller.IsTrusted` stays false.

### CrossSchemaGuards

| Checker | Checks |
|---------|--------|
| `EdgeManifestIsValid(edges)` | Each [CrossSchemaEdge](/docs/sdk-reference/graphql-api/cross-schema-data-loaders) names a real integer foreign key on its source, a target owned as a `DbSet` by the declared target context, and a camelCase field name |
| `EdgeResolversUseLoader(options, crossSchemaProjectSuffix)` | Every resolver on a type extension in a project whose name ends in `crossSchemaProjectSuffix` routes through a `CrossSchemaLoader<,>`: a public method of an `[ExtendObjectType]` class, or of a source-generated `[ObjectType<T>]` extension, that is not `[GraphQLIgnore]` and names `CrossSchemaLoader<,>` in its parameters or body |
| `ExtensionResolversDeclareParentRequirements(options)` | Every property a `[Parent]` resolver reads off its parent, other than the key Trax adds itself, is declared in `[Parent(requires: ...)]` |

### CrossSchemaGuardFixture

| Member | Default | Description |
|--------|---------|-------------|
| `Options` | `new()` | Scan roots and allowlists |
| `Edges` | empty | The edge manifest; empty passes the manifest check |
| `ExpectsCrossSchemaResolvers` | `true` | Whether the scan roots must hold at least one cross-schema `[ExtendObjectType]` resolver |
| `ExpectsParentResolvers` | `true` | Whether they must hold at least one `[Parent]` resolver |
| `Cross_schema_edge_manifest_is_valid` | | Runs `EdgeManifestIsValid(Edges)`; fails on any offender |
| `Cross_schema_edge_resolvers_use_the_batched_loader` | | Runs `EdgeResolversUseLoader(Options)`; fails when it inspected nothing and `ExpectsCrossSchemaResolvers` is true, then on any offender |
| `Extension_resolvers_declare_what_they_read_off_their_parent` | | Runs `ExtensionResolversDeclareParentRequirements(Options)`; fails when it inspected nothing and `ExpectsParentResolvers` is true, then on any offender |
| `AssertInspected(result, expected, what, optOut, options)` | | The shared "inspected nothing" failure, naming the scan roots and the property that opts out. Protected, for a subclass's own guards. |

## Examples

A test class against a host, its setup the issuer and the environment:

```csharp fragment
public class CheckoutTests : TraxHubTests<Program>
{
    protected override string IssueToken(string user, IReadOnlyList<string> roles) =>
        DevJwt.Mint(user, roles[0], TimeProvider.System);

    protected override void ConfigureHost(IWebHostBuilder host) =>
        host.UseEnvironment("Development")
            .UseSetting("ConnectionStrings:Shopfront", TestDatabase.ConnectionString);

    [Test]
    public async Task The_staff_page_is_pushed_a_new_return()
    {
        await using var socket = await Hub.ConnectAsync("bo", Roles.Staff);
        await socket.SubscribePersistedAsync("returns", returnsPushId);
        var first = await socket.NextDataAsync("returns");
        // ...
    }
}
```

The cross-schema guards as a checker:

```csharp compile
using Trax.Api.GraphQL.Testing;
using Trax.Core.Testing;

var result = CrossSchemaGuards.ExtensionResolversDeclareParentRequirements(
    new ArchitectureGuardOptions { SourceScanRoots = ["src"] }
);

if (result.Inspected == 0 || !result.Passed)
    throw new InvalidOperationException(result.FailureMessage);
```

The fixture, subclassed in an NUnit test project:

```csharp fragment
[TestFixture]
public sealed class CrossSchemaGuardTests : CrossSchemaGuardFixture
{
    protected override ArchitectureGuardOptions Options => new() { SourceScanRoots = ["libs"] };
    protected override IReadOnlyList<CrossSchemaEdge> Edges => MyCrossSchemaEdges.All;
}
```

## See also

- [Cross-schema data loaders](/docs/sdk-reference/graphql-api/cross-schema-data-loaders)
- [Architecture Guards](/docs/reference/architecture-guards)

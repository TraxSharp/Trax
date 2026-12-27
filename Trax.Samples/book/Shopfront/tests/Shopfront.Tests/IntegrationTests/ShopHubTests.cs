using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Shopfront.Tests.Generated;
using Trax.Api.Auth.Jwt;
using Trax.Api.GraphQL.Testing;
using Trax.Client;

namespace Shopfront.Tests.IntegrationTests;

// A hub for each test: the shop's own Program, in Development, on the tests' database, which is
// migrated anew first. Its callers sign in with tokens from the hub's own Development issuer.
public abstract class ShopHubTests : TraxHubTests<Program>
{
    [SetUp]
    public Task ResetTheDatabase() => TestDatabase.Reset();

    protected override string IssueToken(string user, IReadOnlyList<string> roles) =>
        Hub.Services.GetRequiredService<TraxDevTokenIssuer>().Mint(user, [.. roles]);

    protected override void ConfigureHost(IWebHostBuilder host) =>
        host.UseEnvironment("Development")
            .UseSetting("ConnectionStrings:Shopfront", TestDatabase.ConnectionString);

    // The client trax client generates from the storefront's manifest, signed in as user with role:
    // every document goes by the id the hub registered.
    private protected ShopClient Shop(string user, string role) => Client(Hub.As(user, role));

    // The same client, signed in as no one.
    private protected ShopClient AnonymousShop() => Client(Hub.Anonymous());

    // The test server's handler is not one the transport can read; the hub answers /trax/graphql
    // without a redirect.
    private static ShopClient Client(HttpClient http) =>
        new(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = http,
                    Endpoint = new Uri("/trax/graphql", UriKind.Relative),
                    HandlerFollowsNoRedirects = true,
                }
            )
        );
}

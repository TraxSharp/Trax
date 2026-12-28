using Microsoft.AspNetCore.Hosting;
using Trax.Api.Tests.Hub;

namespace Trax.Api.GraphQL.Testing.Tests.Hub;

/// <summary>
/// A test class against a host is the fixture and its issuer: each caller signs in through the host's own JWT scheme,
/// over HTTP and over the socket, and an anonymous caller is refused as the host refuses one.
/// </summary>
public class HubFixtureTests : TraxHubTests<Program>
{
    protected override string IssueToken(string user, IReadOnlyList<string> roles) =>
        HubTokensIssuer.Mint(user, roles);

    protected override void ConfigureHost(IWebHostBuilder host) =>
        host.UseEnvironment("Development");

    [Test]
    public async Task A_caller_signs_in_with_the_apps_own_token()
    {
        var id = await CallerQuery.AskAsync(Hub.As("ada", "Customer"));

        id.Should().Be("TraxJwt:ada");
    }

    [Test]
    public async Task A_caller_without_the_role_and_an_anonymous_one_are_refused()
    {
        (await CallerQuery.AskAsync(Hub.As("bo", "Staff"))).Should().BeNull();
        (await CallerQuery.AskAsync(Hub.Anonymous())).Should().BeNull();
    }

    [Test]
    public async Task A_socket_signs_in_with_the_token_and_reads_an_operation()
    {
        var socket = await Hub.ConnectAsync("ada", "Customer");

        await socket.SubscribeAsync("who", CallerQuery.Document);
        var data = await socket.NextDataAsync("who");

        CallerQuery.IdIn(data).Should().Be("TraxJwt:ada");
        var done = await socket.NextAsync("who");
        done.GetProperty("type").GetString().Should().Be("complete");
    }

    [Test]
    public async Task A_socket_connects_only_with_a_payload_and_reads_messages_in_order()
    {
        await using var socket = await TraxHubSocket.ConnectAsync(
            Hub.Server,
            new { authToken = IssueToken("cy", ["Customer"]) }
        );

        await socket.SubscribeAsync("first", CallerQuery.Document);
        await socket.SubscribeAsync("second", "{ __typename }");

        (await socket.NextDataAsync("second"))
            .GetProperty("__typename")
            .GetString()
            .Should()
            .Be("RootQuery");
        CallerQuery.IdIn(await socket.NextDataAsync("first")).Should().Be("TraxJwt:cy");
    }
}

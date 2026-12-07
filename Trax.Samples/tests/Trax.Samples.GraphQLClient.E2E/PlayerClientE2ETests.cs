using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Trax.Core.Extensions;
using Trax.Samples.GraphQLClient.Documents;
using Trax.Samples.GraphQLClient.Schema;

namespace Trax.Samples.GraphQLClient.E2E;

/// <summary>
/// The player sample (<c>Trax.Samples.GraphQLClient</c>): a plain HotChocolate server, a schema Trax does not own,
/// called through <see cref="TraxClient"/> with the sample's <see cref="PlayerDocuments"/>. The root field and the
/// <c>discover.players</c> envelope must return the same player, which is the sample's claim, and a mutation's answer
/// is read like a query's.
/// </summary>
[TestFixture]
public class PlayerClientE2ETests
{
    private WebApplication? _server;
    private HttpClient? _http;
    private TraxClient? _client;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<PlayerStore>();
        PlayerSchemaConfiguration.Configure(builder.Services.AddGraphQLServer());
        _server = builder.Build();
        _server.NotNull().MapGraphQL("/graphql");
        await _server.NotNull().StartAsync(CancellationToken.None);

        _http = _server.NotNull().GetTestClient();
        _client = new TraxClient(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = _http,
                    Endpoint = new Uri("http://localhost/graphql"),
                    // The test server's handler follows no redirects, and the transport cannot inspect it.
                    HandlerFollowsNoRedirects = true,
                }
            )
        );
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        _http?.Dispose();
        if (_server is not null)
            await _server.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task The_root_field_reads_the_player()
    {
        var answer = await _client
            .NotNull()
            .SendAsync(
                PlayerDocuments.Player,
                new PlayerVariables("player-1"),
                CancellationToken.None
            );

        answer.Succeeded.Should().BeTrue(answer.Message);
        var player = answer.Data.NotNull().Player.NotNull();
        player.Name.Should().Be("Aragorn");
        player.Rank.Should().Be("GOLD");
        player.Guild.Should().Be(new GuildSummary("guild-1", "Dragonsworn"));
        player
            .Inventory.Should()
            .Equal(
                new ItemSummary("item-1", "Sword", "WEAPON"),
                new ItemSummary("item-2", "Shield", "ARMOR")
            );
    }

    [Test]
    public async Task The_discover_path_reads_the_same_player_as_the_root_field()
    {
        var byRoot = await _client
            .NotNull()
            .SendAsync(
                PlayerDocuments.Player,
                new PlayerVariables("player-1"),
                CancellationToken.None
            );
        var byPath = await _client
            .NotNull()
            .SendAsync(
                PlayerDocuments.LookupPlayer,
                new PlayerVariables("player-1"),
                CancellationToken.None
            );

        byPath.Succeeded.Should().BeTrue(byPath.Message);
        byPath
            .Data.NotNull()
            .Discover.Players.LookupPlayer.Should()
            .BeEquivalentTo(byRoot.Data.NotNull().Player);
    }

    [Test]
    public async Task An_unknown_player_reads_as_null_data_not_a_failure()
    {
        var answer = await _client
            .NotNull()
            .SendAsync(
                PlayerDocuments.Player,
                new PlayerVariables("player-missing"),
                CancellationToken.None
            );

        answer.Failure.Should().BeNull();
        answer.Errors.Should().BeEmpty();
        answer.Data.NotNull().Player.Should().BeNull();
    }

    [Test]
    public async Task A_rename_answers_with_the_renamed_player()
    {
        var answer = await _client
            .NotNull()
            .SendAsync(
                PlayerDocuments.RenamePlayer,
                new RenameVariables(new RenamePlayerInput("player-2", "Frodo")),
                CancellationToken.None
            );

        answer.Succeeded.Should().BeTrue(answer.Message);
        var renamed = answer.Data.NotNull().RenamePlayer;
        renamed.Id.Should().Be("player-2");
        renamed.Name.Should().Be("Frodo");
        renamed.Level.Should().BeNull();
        renamed.Guild.Should().BeNull();
    }
}

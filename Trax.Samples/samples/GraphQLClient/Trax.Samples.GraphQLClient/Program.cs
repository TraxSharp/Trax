using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Trax.Client;
using Trax.Samples.GraphQLClient;
using Trax.Samples.GraphQLClient.Documents;
using Trax.Samples.GraphQLClient.Schema;

// Single-process sample: hosts a plain HotChocolate GraphQL server, a schema Trax does not own,
// then calls it through Trax.Client, the .NET client for any schema. It reads one player through
// the root field and again through the discover.{namespace} envelope a Trax host uses, checks the
// two agree, then renames another player with a mutation.

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<PlayerStore>();
PlayerSchemaConfiguration.Configure(builder.Services.AddGraphQLServer());

builder.Services.AddRouting();

// 5312: the GraphQLClient sample's range is 5310-5319 (the Gateway's servers take 5310 and 5311).
const string url = "http://localhost:5312";

var app = builder.Build();
app.MapGraphQL("/graphql");
app.Urls.Add(url);

// StartAsync returns once Kestrel is listening, so the client below never races the server.
await app.StartAsync().ConfigureAwait(false);

using var outputs = DemoOutput.Create();
var output = outputs.CreateLogger("demo");

// Trax.Client refuses an HttpClient that follows redirects, which could carry a request somewhere
// the caller never named.
using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
var client = new TraxClient(
    new TraxHttpTransport(
        new TraxHttpTransportOptions { Http = http, Endpoint = new Uri($"{url}/graphql") }
    )
);

// Every answer is a value: data, the server's errors, or a transport failure. Nothing here throws.
var byRoot = await client
    .SendAsync(PlayerDocuments.Player, new PlayerVariables("player-1"))
    .ConfigureAwait(false);
var byPath = await client
    .SendAsync(PlayerDocuments.LookupPlayer, new PlayerVariables("player-1"))
    .ConfigureAwait(false);
var renamed = await client
    .SendAsync(
        PlayerDocuments.RenamePlayer,
        new RenameVariables(new RenamePlayerInput("player-2", "Frodo"))
    )
    .ConfigureAwait(false);

await app.StopAsync().ConfigureAwait(false);

if (
    byRoot.Data?.Player is not { } rootPlayer
    || byPath.Data?.Discover.Players.LookupPlayer is not { } pathPlayer
    || renamed.Data is not { } renameData
)
{
    output.Fail(
        $"The server did not answer: {byRoot.Message ?? byPath.Message ?? renamed.Message}"
    );
    return 1;
}

Print("player        ", rootPlayer);
Print("discover path ", pathPlayer);
Print("renamePlayer  ", renameData.RenamePlayer);

// The records compare by value, but a list compares by reference, so the inventories are compared
// item by item.
var agree =
    rootPlayer with { Inventory = [] } == pathPlayer with { Inventory = [] }
    && rootPlayer.Inventory.SequenceEqual(pathPlayer.Inventory);
output.Say("");
output.Say($"  player == discover path : {agree}");

// The point of the sample is that both reads return the same player, so a disagreement fails the run.
if (agree)
    return 0;
output.Fail("The two reads returned different players.");
return 1;

void Print(string label, PlayerProfile p) =>
    output.Say(
        string.Create(
            CultureInfo.InvariantCulture,
            $"  {label} -> {p.Name} (level {p.Level?.ToString(CultureInfo.InvariantCulture) ?? "none"}, rank {p.Rank}, {p.Inventory.Count} items)"
        )
    );

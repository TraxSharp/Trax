using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Api.GraphQL.Testing;
using Trax.Api.StateMachine.E2E.Fakes;
using Trax.Core.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.StateMachine.Persistence.FromIr;

namespace Trax.Api.StateMachine.E2E;

/// <summary>
/// A view's push, <c>subscription { ordersViewChanged }</c>: the view as its query answers it, at once, then again
/// whenever a write changes what it shows the subscriber. Alice holds the Approver role the orders name under
/// <c>readBy</c>, so her push follows every owner's orders, and each row of another owner's she is shown is recorded
/// once. Carol's follows only her own, and a write to Alice's sends her nothing. Bob reads no view of orders and is
/// refused.
/// </summary>
[TestFixture]
[NonParallelizable]
public class IrMachineViewPushE2ETests
{
    private const string Database = "trax_sm_machine_view_push";
    private const string Push = "subscription { ordersViewChanged { vOrder { id } } }";

    private IHost? _host;

    [OneTimeSetUp]
    public async Task Up()
    {
        await E2EHost.RecreateDatabaseAsync(Database);
        var (machines, host) = IrMachineViewsE2ETests.Machines(readBy: WizardMachine.ApproverRole);
        _host = await E2EHost.StartAsync(
            Database,
            new CountingCharge(),
            new E2EHostOptions
            {
                Instances = machines,
                Views = new MachineViewCatalog(host.Views),
                Services = s =>
                {
                    s.AddSingleton(host);
                    s.AddHostedService<SystemInstanceStarter>();
                },
            }
        );
    }

    [OneTimeTearDown]
    public async Task Down()
    {
        _host?.Dispose();
        await E2EHost.DropDatabaseAsync(Database);
    }

    private IHost Host => _host.NotNull();

    [Test]
    public async Task A_reader_across_owners_is_pushed_another_owners_new_order_and_it_is_recorded_once()
    {
        await using var ws = await GraphQLWs.ConnectAsync(Host, E2EHost.AliceKey);
        await ws.SubscribeAsync("v", Push);
        var first = Ids(await ws.NextDataAsync("v"));

        var carols = await Start(E2EHost.CarolKey);

        var pushed = await NextContaining(ws, carols);
        pushed.Should().Contain(first.Append(carols));
        var moved = await Start(E2EHost.AliceKey);
        await NextContaining(ws, moved);
        (await Reads(carols)).Should().ContainSingle().Which.Should().Be("view:orders");
        await ws.CompleteAsync("v");
    }

    [Test]
    public async Task An_owner_is_pushed_their_own_orders_and_nothing_of_anothers()
    {
        await using var ws = await GraphQLWs.ConnectAsync(Host, E2EHost.CarolKey);
        await ws.SubscribeAsync("v", Push);
        await ws.NextDataAsync("v");

        var alices = await Start(E2EHost.AliceKey);
        var carols = await Start(E2EHost.CarolKey);

        var pushed = await NextContaining(ws, carols);
        pushed.Should().NotContain(alices, "Carol reads only her own orders");
        await ws.CompleteAsync("v");
    }

    [Test]
    public async Task A_caller_who_is_not_a_reader_of_the_view_is_refused()
    {
        await using var ws = await GraphQLWs.ConnectAsync(Host, E2EHost.BobKey);
        await ws.SubscribeAsync("v", Push);

        var message = await ws.NextAsync("v");

        message.GetRawText().Should().Contain("FORBIDDEN");
    }

    // The next pushes until one lists the order; a push that does not is a write it may see that came first.
    private static async Task<List<string?>> NextContaining(TraxHubSocket ws, string id)
    {
        while (true)
        {
            var ids = Ids(await ws.NextDataAsync("v").ConfigureAwait(false));
            if (ids.Contains(id))
                return ids;
        }
    }

    private static List<string?> Ids(JsonElement data) =>
        data.GetProperty("ordersViewChanged")
            .GetProperty("vOrder")
            .EnumerateArray()
            .Select(r => r.GetProperty("id").GetString())
            .ToList();

    private async Task<List<string>> Reads(string id)
    {
        var scope = Host.Services.CreateAsyncScope();
        await using var disposal = scope.ConfigureAwait(false);
        var instance = Guid.Parse(id);
        return await scope
            .ServiceProvider.GetRequiredService<IDataContext>()
            .MachineReads.AsNoTracking()
            .Where(r => r.InstanceId == instance)
            .Select(r => r.Via)
            .ToListAsync()
            .ConfigureAwait(false);
    }

    private async Task<string> Start(string key)
    {
        using var doc = await Host.PostAsync(
                $$"""mutation { machines { vOrder { start(requestId: "s-{{Guid.NewGuid():N}}") { id } } } }""",
                apiKey: key
            )
            .ConfigureAwait(false);
        return doc
            .RootElement.GetProperty("data")
            .GetProperty("machines")
            .GetProperty("vOrder")
            .GetProperty("start")
            .GetProperty("id")
            .GetString()
            .NotNull();
    }
}

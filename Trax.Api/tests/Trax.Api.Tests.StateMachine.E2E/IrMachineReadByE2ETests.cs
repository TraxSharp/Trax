using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Api.StateMachine.E2E.Fakes;
using Trax.Core.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.StateMachine.Persistence.FromIr;

namespace Trax.Api.StateMachine.E2E;

/// <summary>
/// A machine whose host file names a <c>readBy</c> role serves every owner's instances to a caller holding it: the
/// typed <c>get</c> answers it and a view lists them, and each read of another owner's instance is recorded
/// (<c>trax.machine_read</c>). The caller still cannot move one, and a caller without the role reads only their own.
/// Here Alice holds the Approver role the orders name, and Carol, a Payer, owns the orders read.
/// </summary>
[TestFixture]
[NonParallelizable]
public class IrMachineReadByE2ETests
{
    private const string Database = "trax_sm_machine_read_by";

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

    // The user keys the API-key principals act as.
    private const string Alice = "TraxApiKey:alice";
    private const string Carol = "TraxApiKey:carol";

    private IHost Host => _host.NotNull();

    [Test]
    public async Task A_reader_in_the_role_lists_another_owners_order_and_the_read_is_recorded()
    {
        var carols = await Start(E2EHost.CarolKey);
        var alices = await Start(E2EHost.AliceKey);

        (await OrderIds(E2EHost.AliceKey)).Should().Contain([carols, alices]);
        (await OrderIds(E2EHost.CarolKey))
            .Should()
            .Contain(carols)
            .And.NotContain(alices, "Carol holds no reader role");
        (await Reads(carols))
            .Should()
            .ContainSingle()
            .Which.Should()
            .Be((Alice, Carol, "view:orders"));
        (await Reads(alices)).Should().BeEmpty("Alice reading her own is not recorded");
    }

    [Test]
    public async Task A_reader_in_the_role_gets_another_owners_order_and_cannot_move_it()
    {
        var carols = await Start(E2EHost.CarolKey);

        using var got = await Host.PostAsync(
            $$"""{ machines { vOrder { get(id: "{{carols}}") { state } } } }""",
            apiKey: E2EHost.AliceKey
        );
        got.RootElement.GetProperty("data")
            .GetProperty("machines")
            .GetProperty("vOrder")
            .GetProperty("get")
            .GetProperty("state")
            .GetString()
            .Should()
            .Be("Draft");
        (await Reads(carols)).Should().Contain((Alice, Carol, "get"));

        using var placed = await Host.PostAsync(
            $$"""mutation { machines { vOrder { place(id: "{{carols}}", requestId: "p-{{carols}}") { state problem { code } } } } }""",
            apiKey: E2EHost.AliceKey
        );
        placed
            .RootElement.GetProperty("data")
            .GetProperty("machines")
            .GetProperty("vOrder")
            .GetProperty("place")
            .GetProperty("problem")
            .GetProperty("code")
            .GetString()
            .Should()
            .Be(
                "FORBIDDEN",
                "reading another owner's order does not let the reader move it, and a reader is told so"
            );
        (await Reads(carols)).Should().Contain((Alice, Carol, "refused:Place"));
    }

    [Test]
    public async Task A_caller_without_the_role_gets_nothing_of_another_owners()
    {
        var carols = await Start(E2EHost.CarolKey);

        using var got = await Host.PostAsync(
            $$"""{ machines { vOrder { get(id: "{{carols}}") { state } } } }""",
            apiKey: E2EHost.BobKey
        );
        got.RootElement.GetProperty("data")
            .GetProperty("machines")
            .GetProperty("vOrder")
            .GetProperty("get")
            .ValueKind.Should()
            .Be(JsonValueKind.Null);
        (await Reads(carols)).Should().BeEmpty();
    }

    private async Task<List<string?>> OrderIds(string key)
    {
        using var doc = await Host.PostAsync("{ views { orders { vOrder { id } } } }", apiKey: key)
            .ConfigureAwait(false);
        return doc
            .RootElement.GetProperty("data")
            .GetProperty("views")
            .GetProperty("orders")
            .GetProperty("vOrder")
            .EnumerateArray()
            .Select(r => r.GetProperty("id").GetString())
            .ToList();
    }

    private async Task<List<(string Reader, string Owner, string Via)>> Reads(string id)
    {
        var scope = Host.Services.CreateAsyncScope();
        await using var disposal = scope.ConfigureAwait(false);
        var instance = Guid.Parse(id);
        return await scope
            .ServiceProvider.GetRequiredService<IDataContext>()
            .MachineReads.AsNoTracking()
            .Where(r => r.InstanceId == instance)
            .Select(r => new ValueTuple<string, string, string>(r.ReaderKey, r.OwnerKey, r.Via))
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

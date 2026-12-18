using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.StateMachine.Persistence.Integration.Fixtures;
using MachineRead = Trax.Effect.Models.MachineRead.MachineRead;

namespace Trax.StateMachine.Persistence.Integration;

/// <summary>
/// A trigger a machine says is <c>MovedBy</c> roles is fired by a caller holding one on every owner's instances, and
/// the move is recorded (<c>trax.machine_read</c>, via <c>move:&lt;trigger&gt;</c>) under the owner's key. Every other
/// trigger, and every caller without the role, still moves only their own: another's instance is not found.
/// </summary>
[TestFixture(StoreProvider.Postgres)]
[TestFixture(StoreProvider.Sqlite)]
public class MovedByTests(StoreProvider provider)
{
    private InstanceHost? _host;

    [OneTimeSetUp]
    public void SetUp() => _host = InstanceHost.Create(provider);

    [OneTimeTearDown]
    public void TearDown() => _host?.Dispose();

    private InstanceHost Host => _host.NotNull();

    private static string NewUser() => $"u-{Guid.NewGuid():N}";

    private async Task<Guid> Seed(string owner)
    {
        var id = Guid.NewGuid();
        await Host.Seed(
                owner,
                id,
                new Snapshot
                {
                    Machine = InquiryMachine.Id,
                    Version = 1,
                    State = nameof(InquiryState.Open),
                    Context = new JsonObject(),
                }
            )
            .ConfigureAwait(false);
        return id;
    }

    private async Task<AdvanceOutcome> Fire(Actor actor, Guid id, InquiryTrigger trigger)
    {
        using var scope = Host.Scope();
        return await Host.Service(scope, InquiryMachine.Id)
            .Advance(actor, id, trigger.ToString())
            .ConfigureAwait(false);
    }

    private async Task<string> State(Guid id) =>
        (await Host.Rows(id).ConfigureAwait(false)).Should().ContainSingle().Subject.State;

    private async Task<List<MachineRead>> Reads(Guid id)
    {
        using var scope = Host.Scope();
        return await scope
            .ServiceProvider.GetRequiredService<IDataContext>()
            .MachineReads.AsNoTracking()
            .Where(r => r.InstanceId == id)
            .ToListAsync()
            .ConfigureAwait(false);
    }

    [Test]
    public async Task Staff_move_a_customers_instance_and_the_move_is_recorded()
    {
        var owner = NewUser();
        var staff = NewUser();
        var id = await Seed(owner);

        var outcome = await Fire(new Actor.Client(staff, "staff"), id, InquiryTrigger.Answer);

        outcome
            .Should()
            .BeOfType<AdvanceOutcome.Advanced>()
            .Which.Snapshot.State.Should()
            .Be(nameof(InquiryState.Answered));
        (await State(id)).Should().Be(nameof(InquiryState.Answered));
        var read = (await Reads(id)).Should().ContainSingle().Subject;
        read.OwnerKey.Should().Be(owner);
        read.ReaderKey.Should().Be(staff);
        read.Via.Should().Be("move:Answer");
        (await Host.Rows(id)).Should().ContainSingle().Which.UserKey.Should().Be(owner);
    }

    [Test]
    public async Task A_reader_whose_role_the_trigger_does_not_name_is_refused_and_it_is_recorded()
    {
        var id = await Seed(NewUser());

        var outcome = await Fire(new Actor.Client(NewUser(), "support"), id, InquiryTrigger.Answer);

        outcome
            .Should()
            .BeOfType<AdvanceOutcome.Rejected>()
            .Which.Reason.Should()
            .Be(RefusalCode.Forbidden);
        (await State(id)).Should().Be(nameof(InquiryState.Open));
        (await Reads(id)).Should().ContainSingle().Which.Via.Should().Be("refused:Answer");
    }

    [Test]
    public async Task Staff_are_refused_a_trigger_that_names_no_role_on_a_customers_instance()
    {
        var id = await Seed(NewUser());

        var outcome = await Fire(new Actor.Client(NewUser(), "staff"), id, InquiryTrigger.Close);

        outcome
            .Should()
            .BeOfType<AdvanceOutcome.Rejected>()
            .Which.Reason.Should()
            .Be(RefusalCode.Forbidden);
        (await State(id)).Should().Be(nameof(InquiryState.Open));
        (await Reads(id)).Should().ContainSingle().Which.Via.Should().Be("refused:Close");
    }

    [Test]
    public async Task A_reader_moving_an_id_that_names_no_instance_is_told_it_is_not_found()
    {
        var outcome = await Fire(
            new Actor.Client(NewUser(), "support"),
            Guid.NewGuid(),
            InquiryTrigger.Answer
        );

        outcome.Should().BeOfType<AdvanceOutcome.NotFound>();
    }

    [Test]
    public async Task The_owner_still_moves_their_own_and_nothing_is_recorded()
    {
        var owner = NewUser();
        var id = await Seed(owner);

        (await Fire(new Actor.Client(owner, "customer"), id, InquiryTrigger.Answer))
            .Should()
            .BeOfType<AdvanceOutcome.Advanced>();
        (await Reads(id)).Should().BeEmpty();
    }

    [Test]
    public async Task A_customer_is_not_let_move_another_customers_instance()
    {
        var id = await Seed(NewUser());

        (await Fire(new Actor.Client(NewUser(), "customer"), id, InquiryTrigger.Answer))
            .Should()
            .BeOfType<AdvanceOutcome.NotFound>();
        (await State(id)).Should().Be(nameof(InquiryState.Open));
    }
}

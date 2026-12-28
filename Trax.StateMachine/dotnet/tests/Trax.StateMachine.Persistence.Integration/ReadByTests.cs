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
/// A machine that names roles under <c>ReadBy</c> lets a caller holding one read every owner's instances, through
/// <c>get</c> and the push, and records each such read (<c>trax.machine_read</c>). It grants reading only: the reader
/// cannot move the instance. A caller without the role, and any caller of a machine that names none, reads nothing it
/// does not own, as before. An owner reading their own is not recorded.
/// </summary>
[TestFixture(StoreProvider.Postgres)]
[TestFixture(StoreProvider.Sqlite)]
public class ReadByTests(StoreProvider provider)
{
    private InstanceHost? _host;

    [OneTimeSetUp]
    public void SetUp() => _host = InstanceHost.Create(provider);

    [OneTimeTearDown]
    public void TearDown() => _host?.Dispose();

    private InstanceHost Host => _host.NotNull();

    private static string NewUser() => $"u-{Guid.NewGuid():N}";

    private async Task<Guid> Seed(string owner, string machine, Guid? id = null)
    {
        var at = id ?? Guid.NewGuid();
        await Host.Seed(
                owner,
                at,
                new Snapshot
                {
                    Machine = machine,
                    Version = 1,
                    State = string.Equals(machine, InquiryMachine.Id, StringComparison.Ordinal)
                        ? nameof(InquiryState.Open)
                        : "Draft",
                    Context = new JsonObject { ["text"] = "mine" },
                }
            )
            .ConfigureAwait(false);
        return at;
    }

    private async Task<LoadResult> Load(string machine, Actor actor, Guid id)
    {
        using var scope = Host.Scope();
        return await Host.Service(scope, machine).Load(actor, id).ConfigureAwait(false);
    }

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
    public async Task A_reader_in_the_role_reads_another_owners_instance_and_the_read_is_recorded()
    {
        var owner = NewUser();
        var reader = NewUser();
        var id = await Seed(owner, InquiryMachine.Id);

        var loaded = await Load(InquiryMachine.Id, new Actor.Client(reader, "staff"), id);

        loaded
            .Should()
            .BeOfType<LoadResult.Loaded>()
            .Which.Snapshot.Context["text"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("mine");
        var read = (await Reads(id)).Should().ContainSingle().Subject;
        read.OwnerKey.Should().Be(owner);
        read.ReaderKey.Should().Be(reader);
        read.Machine.Should().Be(InquiryMachine.Id);
        read.Via.Should().Be("get");
        read.DraftRowId.Should().Be(await Host.RowId(id));
    }

    [Test]
    public async Task A_reader_cannot_move_the_instance_it_reads()
    {
        var owner = NewUser();
        var id = await Seed(owner, InquiryMachine.Id);
        using var scope = Host.Scope();

        var outcome = await Host.Service(scope, InquiryMachine.Id)
            .Advance(new Actor.Client(NewUser(), "staff"), id, nameof(InquiryTrigger.Close));

        outcome.Should().NotBeOfType<AdvanceOutcome.Advanced>("reading is not sending");
        (await Host.Rows(id))
            .Should()
            .ContainSingle()
            .Which.State.Should()
            .Be(nameof(InquiryState.Open));
    }

    [Test]
    public async Task A_caller_without_the_role_reads_nothing_and_nothing_is_recorded()
    {
        var id = await Seed(NewUser(), InquiryMachine.Id);

        (await Load(InquiryMachine.Id, new Actor.Client(NewUser(), "customer"), id))
            .Should()
            .BeOfType<LoadResult.NotFound>();
        (await Reads(id)).Should().BeEmpty();
    }

    [Test]
    public async Task A_machine_that_names_no_reader_lets_no_role_read_across_owners()
    {
        var id = await Seed(NewUser(), "note");

        (await Load("note", new Actor.Client(NewUser(), "staff"), id))
            .Should()
            .BeOfType<LoadResult.NotFound>();
        (await Reads(id)).Should().BeEmpty();
    }

    [Test]
    public async Task An_owner_reading_their_own_is_not_recorded()
    {
        var owner = NewUser();
        var id = await Seed(owner, InquiryMachine.Id);

        (await Load(InquiryMachine.Id, new Actor.Client(owner, "staff"), id))
            .Should()
            .BeOfType<LoadResult.Loaded>();
        (await Reads(id)).Should().BeEmpty();
    }

    [Test]
    public async Task An_id_two_owners_share_is_read_by_neither_across_owners()
    {
        var id = Guid.NewGuid();
        await Seed(NewUser(), InquiryMachine.Id, id);
        await Seed(NewUser(), InquiryMachine.Id, id);

        (await Load(InquiryMachine.Id, new Actor.Client(NewUser(), "staff"), id))
            .Should()
            .BeOfType<LoadResult.NotFound>("an id is unique per owner only");
        (await Reads(id)).Should().BeEmpty();
    }

    [Test]
    public async Task The_push_opens_for_a_reader_in_the_role_and_the_read_is_recorded()
    {
        var owner = NewUser();
        var reader = NewUser();
        var id = await Seed(owner, InquiryMachine.Id);
        using var scope = Host.Scope();

        var access = (ISnapshotWatchAccess)Host.Service(scope, InquiryMachine.Id);

        var row = await access.AuthorizeWatch(new Actor.Client(reader, "staff"), id);

        row.Should().Be(await Host.RowId(id));
        (await Reads(id)).Should().ContainSingle().Which.Via.Should().Be("changed");
    }
}

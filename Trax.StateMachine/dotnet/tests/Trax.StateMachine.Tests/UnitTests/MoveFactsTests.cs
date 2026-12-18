using System.Text.Json.Nodes;
using AwesomeAssertions;
using Ingest.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Trax.Core.Extensions;
using Trax.Effect.Enums;
using Trax.StateMachine.Persistence;
using Trax.StateMachine.Tests.Fakes;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// What the host gives a move besides its context and input: the time from the container's clock, and the value of
/// each lookup the move's rules read, resolved from the container. A move that reads no lookup runs none.
/// </summary>
public class MoveFactsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static readonly Snapshot Delivered = new()
    {
        Machine = "lookup",
        Version = 1,
        State = "Delivered",
        Context = new JsonObject(),
    };

    private static readonly MachineLookupOwner Owner = new(
        "lookup",
        Guid.Empty,
        SnapshotOwnerKind.User,
        "user:ada"
    );

    private static ServiceProvider Services() =>
        new ServiceCollection()
            .AddSingleton<TimeProvider>(new FakeTimeProvider(Now))
            .BuildServiceProvider();

    [Test]
    public async Task A_move_gets_the_containers_time_and_the_lookups_it_reads()
    {
        await using var services = Services();

        var facts = await MoveFacts.Gather(
            LookupMachine.Built,
            Delivered,
            "SendReturn",
            input: null,
            Owner,
            services,
            CancellationToken.None
        );

        facts.Now.Should().Be(Now);
        facts
            .Lookups["deliveredAt"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be(DeliveredAtLookup.Delivered);
        LookupMachine
            .Built.Engine.Advance(Delivered, "SendReturn", input: null, facts)
            .Should()
            .BeOfType<AdvanceResult.Transitioned>();
    }

    [Test]
    public async Task A_move_that_reads_no_lookup_runs_none()
    {
        await using var services = Services();

        var facts = await MoveFacts.Gather(
            LookupMachine.Built,
            Delivered with
            {
                State = "Returning",
            },
            "SendReturn",
            input: null,
            Owner,
            services,
            CancellationToken.None
        );

        facts.Lookups.Should().BeEmpty();
    }

    [Test]
    public void A_machine_that_reads_a_lookup_with_none_bound_is_refused()
    {
        var m = new MachineBuilder<WindowState, WindowTrigger>();
        m.Id("unbound").Version(1).StartsAt(WindowState.Delivered, () => new JsonObject());
        m.In(WindowState.Delivered)
            .Context()
            .On(WindowTrigger.SendReturn)
            .When(Rules.Lookup("deliveredAt").Within(TimeSpan.FromDays(30)))
            .Because(LookupMachine.Closed)
            .To(WindowState.Returning);
        m.In(WindowState.Returning).Context();

        var build = () => m.Build();

        build.Should().Throw<InvalidOperationException>().WithMessage("*lookup 'deliveredAt'*");
    }

    [Test]
    public void An_outcome_guarded_by_a_lookup_is_refused()
    {
        var m = new MachineBuilder<IngestState, IngestTrigger>();
        m.Id("ingest").Version(1).StartsAt(IngestState.Idle, () => new JsonObject());
        m.In(IngestState.Idle).Context().On(IngestTrigger.Start).To(IngestState.Fetching);

        var declare = () =>
            m.In(IngestState.Fetching)
                .Context()
                .Invokes<IFetchTrain, FetchInput, FetchOutput>(_ => new FetchInput("s"))
                .OnDone(IngestState.Fetched, when: Rules.Lookup("deliveredAt").IsTrue());

        declare
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*outcome of Fetching with the lookup 'deliveredAt'*");
    }
}

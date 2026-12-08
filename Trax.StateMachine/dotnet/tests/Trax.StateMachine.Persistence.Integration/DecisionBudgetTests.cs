using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Decisions;
using Trax.Core.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Enums;
using Trax.Effect.Models;
using Trax.StateMachine.Features;
using Trax.StateMachine.Persistence.Decisions;
using Trax.StateMachine.Persistence.FromIr;
using Trax.StateMachine.Persistence.Integration.Fakes;
using Trax.StateMachine.Persistence.Integration.Fixtures;

namespace Trax.StateMachine.Persistence.Integration;

/// <summary>
/// A decision is a paid model call that ends in a second, so the live-run cap bounds how many run at once but not how
/// many are asked. Each owner is held to a budget of decisions per window, counted in the transaction that enters the
/// deciding state: past it the send is refused with the host's message, the ticket stays a draft where it was, and
/// nothing is queued or asked. Concurrent sends never pass it together, and one owner's spending is not another's.
/// </summary>
[TestFixture(StoreProvider.Postgres)]
[TestFixture(StoreProvider.Sqlite)]
public class DecisionBudgetTests(StoreProvider provider)
{
    private string? _dir;

    [SetUp]
    public async Task SetUp() => _dir = await TicketMachines.Write();

    [TearDown]
    public void TearDown() => Directory.Delete(_dir.NotNull(), recursive: true);

    [Test]
    public async Task Fifty_sends_against_a_budget_of_twenty_reach_the_decider_twenty_times()
    {
        var launcher = new RecordingLauncher();
        using var host = Host(launcher, b => b.PerOwner = 20);
        var ada = NewUser();
        var tickets = new List<Guid>();
        for (var i = 0; i < 50; i++)
            tickets.Add(await Start(host, ada));

        var outcomes = new List<AdvanceOutcome>();
        foreach (var ticket in tickets.Take(15))
        {
            outcomes.Add(await Send(host, ada, ticket));
            await EndRuns(host, ada);
        }
        // Ten at once, with five left in the budget: the count is taken under the owner's lock, so only five pass.
        outcomes.AddRange(
            await Task.WhenAll(tickets.Skip(15).Take(10).Select(t => Send(host, ada, t)))
        );
        await EndRuns(host, ada);
        foreach (var ticket in tickets.Skip(25))
            outcomes.Add(await Send(host, ada, ticket));

        outcomes.OfType<AdvanceOutcome.Advanced>().Should().HaveCount(20);
        outcomes
            .Skip(15)
            .Take(10)
            .OfType<AdvanceOutcome.Advanced>()
            .Should()
            .HaveCount(5, "concurrent sends never pass the budget together");
        var refused = outcomes.OfType<AdvanceOutcome.Rejected>().ToList();
        refused.Should().HaveCount(30);
        refused
            .Should()
            .AllSatisfy(r =>
            {
                r.Reason.Should().Be(RefusalCode.InvokeLimitReached);
                r.Detail.Should().Be(DecisionBudgetOptions.DefaultRefusalMessage);
            });
        launcher.Launches.Should().HaveCount(20, "only the sends within the budget asked");

        var states = new List<string>();
        foreach (var ticket in tickets)
            states.Add(await StateOf(host, ada, ticket));
        states
            .Count(s => string.Equals(s, "New", StringComparison.Ordinal))
            .Should()
            .Be(30, "a refused send leaves its ticket where it was");
        states.Count(s => string.Equals(s, "Triaging", StringComparison.Ordinal)).Should().Be(20);

        var bo = NewUser();
        (await Send(host, bo, await Start(host, bo)))
            .Should()
            .BeOfType<AdvanceOutcome.Advanced>("another owner has a budget of their own");
    }

    [Test]
    public async Task A_decision_with_a_budget_of_its_own_is_held_to_it()
    {
        var launcher = new RecordingLauncher();
        using var host = Host(
            launcher,
            b =>
            {
                b.PerOwner = 20;
                b.RefusalMessage = "Slow down.";
                b.Decision("ticket-route", perOwner: 3);
            }
        );
        var ada = NewUser();

        var outcomes = new List<AdvanceOutcome>();
        for (var i = 0; i < 4; i++)
            outcomes.Add(await Send(host, ada, await Start(host, ada)));

        outcomes.Take(3).Should().AllBeOfType<AdvanceOutcome.Advanced>();
        outcomes[3]
            .Should()
            .BeOfType<AdvanceOutcome.Rejected>()
            .Which.Detail.Should()
            .Be("Slow down.", "the host's message is what the client is told");
        launcher.Launches.Should().HaveCount(3);
    }

    [Test]
    public async Task A_system_owned_fire_past_the_budget_is_dropped_and_asks_nothing()
    {
        var launcher = new RecordingLauncher();
        using var host = Host(launcher, b => b.SystemOwned = 1);
        var first = await SystemTicket(host);
        var second = await SystemTicket(host);

        (await Fire(host, first))
            .Should()
            .BeOfType<ServerFire.Fired.Moved>()
            .Which.State.Should()
            .Be("Triaging");
        var refused = await Fire(host, second);

        refused
            .Should()
            .BeOfType<ServerFire.Fired.Failed>(
                "a fire past the budget is done with, logged by the runner and not tried again"
            )
            .Which.Why.Should()
            .Contain("system-owned")
            .And.Contain("ticket-route");
        launcher.Launches.Should().ContainSingle();
        (await SystemStateOf(host, second)).Should().Be("New");
    }

    [Test]
    public async Task A_budget_for_a_decision_the_host_file_does_not_declare_is_refused_at_startup()
    {
        var act = () =>
            Host(new RecordingLauncher(), b => b.Decision("ticket-rout", perOwner: 1)).Dispose();

        act.Should().Throw<ArgumentException>().WithMessage("*'ticket-rout'*");
    }

    private static IEnumerable<TestCaseData> Unworkable()
    {
        yield return new TestCaseData(
            (Action<DecisionBudgetOptions>)(b => b.PerOwner = -1),
            typeof(ArgumentOutOfRangeException),
            "*PerOwner cannot be negative*"
        ).SetArgDisplayNames("a negative budget per owner");
        yield return new TestCaseData(
            (Action<DecisionBudgetOptions>)(b => b.SystemOwned = -1),
            typeof(ArgumentOutOfRangeException),
            "*SystemOwned cannot be negative*"
        ).SetArgDisplayNames("a negative system-owned budget");
        yield return new TestCaseData(
            (Action<DecisionBudgetOptions>)(b => b.Window = TimeSpan.Zero),
            typeof(ArgumentOutOfRangeException),
            "*Window must be more than zero*"
        ).SetArgDisplayNames("a zero window");
        yield return new TestCaseData(
            (Action<DecisionBudgetOptions>)(
                b => b.Window = DecisionBudgetOptions.MaxWindow + TimeSpan.FromSeconds(1)
            ),
            typeof(ArgumentOutOfRangeException),
            "*Window must be more than zero and at most*"
        ).SetArgDisplayNames("a window past the longest");
        yield return new TestCaseData(
            (Action<DecisionBudgetOptions>)(b => b.RefusalMessage = " "),
            typeof(ArgumentException),
            "*RefusalMessage cannot be empty*"
        ).SetArgDisplayNames("an empty refusal message");
    }

    [TestCaseSource(nameof(Unworkable))]
    public void A_budget_the_check_cannot_work_with_is_refused_at_registration(
        Action<DecisionBudgetOptions> budget,
        Type refusal,
        string message
    )
    {
        var act = () => Host(new RecordingLauncher(), budget).Dispose();

        act.Should()
            .Throw<ArgumentException>(
                "a negative budget, a window that counts nothing or reaches past the run history, or a "
                    + "message that tells the client nothing would leave the budget unenforced"
            )
            .WithMessage(message)
            .Which.Should()
            .BeOfType(refusal);
    }

    private InstanceHost Host(RecordingLauncher launcher, Action<DecisionBudgetOptions> budget) =>
        InstanceHost.Create(
            provider,
            launcher: launcher,
            options: o => o.ServeFeatures(_dir.NotNull()).DecisionBudget(budget),
            services: s => s.AddKeyedSingleton<IDecider>("default", new ScriptedDecider())
        );

    private static string NewUser() => $"budget-{Guid.NewGuid():N}";

    private static async Task<Guid> Start(InstanceHost host, string user)
    {
        using var scope = host.Scope();
        return (
            await host.Service(scope, "ticket")
                .Start(
                    DeskRoles.Client(user),
                    new JsonObject(),
                    requestId: Guid.NewGuid().ToString("N")
                )
                .ConfigureAwait(false)
        )
            .Should()
            .BeOfType<StartOutcome.Started>()
            .Subject.Id;
    }

    private static async Task<AdvanceOutcome> Send(InstanceHost host, string user, Guid ticket)
    {
        using var scope = host.Scope();
        return await host.Service(scope, "ticket")
            .Advance(
                DeskRoles.Client(user),
                ticket,
                "Send",
                new JsonObject { ["message"] = "my order never came" },
                requestId: Guid.NewGuid().ToString("N")
            )
            .ConfigureAwait(false);
    }

    private static async Task<string> StateOf(InstanceHost host, string user, Guid ticket)
    {
        using var scope = host.Scope();
        return (await host.Service(scope, "ticket").Load(user, ticket).ConfigureAwait(false))
            .Should()
            .BeOfType<LoadResult.Loaded>()
            .Subject.Snapshot.State;
    }

    // Takes the queued runs out of the live-run cap, so the budget is what refuses: a cancelled entry is not live, and
    // its row is kept, so it still counts against the budget.
    private static async Task EndRuns(InstanceHost host, string user)
    {
        var starter = RunStarter.OfUserKey(user);
        using var scope = host.Scope();
        await scope
            .ServiceProvider.GetRequiredService<IDataContext>()
            .WorkQueues.Where(w => w.Status == WorkQueueStatus.Queued && w.StarterHash == starter)
            .ExecuteUpdateAsync(s => s.SetProperty(w => w.Status, WorkQueueStatus.Cancelled))
            .ConfigureAwait(false);
    }

    // A system-owned ticket in New, as host code or a policy's source would hold one. The decisions system-owned
    // instances set off are counted host-wide, so the entries an earlier test left are cleared first.
    private static async Task<Guid> SystemTicket(InstanceHost host)
    {
        using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var context = services.GetRequiredService<IDataContext>();
        await context
            .WorkQueues.Where(w =>
                w.TrainName == DeclaredDecision.Train
                && w.InvokingOwnerKind == SnapshotOwnerKind.System
            )
            .ExecuteDeleteAsync()
            .ConfigureAwait(false);
        var machine = Ticket(services);
        var id = Guid.NewGuid();
        (
            await services
                .GetRequiredService<InvokeOutbox>()
                .Insert(
                    DraftOwner.System,
                    id,
                    machine.InitialSnapshot(context: null),
                    entering: null,
                    CancellationToken.None
                )
                .ConfigureAwait(false)
        )
            .Should()
            .BeOfType<InvokeWrite.Written>();
        return id;
    }

    // Fires Send on a system-owned ticket as the policy runner does: the server's write, in a transaction of its own.
    private static async Task<ServerFire.Fired> Fire(InstanceHost host, Guid ticket)
    {
        using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var context = services.GetRequiredService<IDataContext>();
        using var transaction = await context.BeginTransaction().ConfigureAwait(false);
        var row =
            await ServerFire
                .RowOf(context, "ticket", ticket, CancellationToken.None)
                .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The ticket has no row.");
        var fired = await ServerFire
            .Fire(
                services,
                context,
                new Dictionary<string, IMachineInternals>(StringComparer.Ordinal)
                {
                    ["ticket"] = Ticket(services),
                },
                row,
                "Send",
                new JsonObject { ["message"] = "the warehouse is on fire" },
                TransitionNote.Policy("Send"),
                beforeFiring: null,
                CancellationToken.None
            )
            .ConfigureAwait(false);
        await transaction.Commit().ConfigureAwait(false);
        return fired;
    }

    private static async Task<string> SystemStateOf(InstanceHost host, Guid ticket)
    {
        using var scope = host.Scope();
        return await scope
            .ServiceProvider.GetRequiredService<IDataContext>()
            .SnapshotDrafts.AsNoTracking()
            .Where(d => d.Machine == "ticket" && d.Id == ticket)
            .Select(d => d.State)
            .SingleAsync()
            .ConfigureAwait(false);
    }

    private static IMachineInternals Ticket(IServiceProvider services) =>
        services
            .GetServices<IMachine>()
            .OfType<IMachineInternals>()
            .Single(m => string.Equals(((IMachine)m).Name, "ticket", StringComparison.Ordinal));
}

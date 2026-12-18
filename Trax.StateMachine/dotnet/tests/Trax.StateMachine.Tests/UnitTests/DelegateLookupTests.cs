using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Trax.Core.Extensions;
using Trax.Effect.Enums;
using Trax.StateMachine.Persistence;
using Trax.StateMachine.Tests.Fakes;
using static Trax.StateMachine.Rules;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// A lookup registered as a typed delegate: Trax parses the context field it is given into the delegate's parameter,
/// runs it for the instance's owner in a scope of its own, and writes an instant it returns as the rule reads it. A
/// field that is null or does not parse runs nothing and fails the guard; a value the delegate cannot find is absent,
/// which fails the guard unless the rule lets an absent value through.
/// </summary>
public class DelegateLookupTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    // 3179f9c4-07ba-4f64-ac64-e7026995cc89
    private static readonly Guid Known = new(
        0x3179f9c4,
        0x07ba,
        0x4f64,
        0xac,
        0x64,
        0xe7,
        0x02,
        0x69,
        0x95,
        0xcc,
        0x89
    );
    private static readonly MachineLookupOwner Ada = new(
        "orders",
        Guid.Empty,
        SnapshotOwnerKind.User,
        "user:ada"
    );

    public sealed record OrderContext
    {
        public Guid? OrderId { get; init; }
    }

    // When each order was placed, by the user who owns it: what the delegate reads, as a database would.
    public sealed class Orders
    {
        public IDictionary<(string Owner, Guid Order), DateTimeOffset> Placed { get; } =
            new Dictionary<(string Owner, Guid Order), DateTimeOffset>();
    }

    private static BuiltMachine<WindowState, WindowTrigger> Machine(Rule window)
    {
        var m = new MachineBuilder<WindowState, WindowTrigger>();
        m.Id("orders")
            .Version(1)
            .StartsAt(WindowState.Delivered, () => new JsonObject())
            .Context<OrderContext>()
            .LookupFrom("orderedAt", (OrderContext c) => c.OrderId);
        m.In(WindowState.Delivered)
            .On(WindowTrigger.SendReturn)
            .When(window)
            .Because("The return window has closed.")
            .To(WindowState.Returning);
        return m.Build();
    }

    private static readonly BuiltMachine<WindowState, WindowTrigger> Closed = Machine(
        Lookup("orderedAt").Within(TimeSpan.FromDays(30))
    );

    private static readonly BuiltMachine<WindowState, WindowTrigger> Lenient = Machine(
        Lookup("orderedAt").AbsentOr().Within(TimeSpan.FromDays(30))
    );

    private static ServiceProvider Services(List<MachineLookupOwner>? seen = null)
    {
        var orders = new Orders();
        orders.Placed[("user:ada", Known)] = Now.AddDays(-3).ToOffset(TimeSpan.FromHours(-7));
        var options = new StateMachineOptions().Lookup(
            "orderedAt",
            (Guid orderId, MachineLookupOwner owner, Orders all, CancellationToken _) =>
            {
                seen?.Add(owner);
                return Task.FromResult<DateTimeOffset?>(
                    owner.UserKey is { } key && all.Placed.TryGetValue((key, orderId), out var at)
                        ? at
                        : null
                );
            }
        );
        return new ServiceCollection()
            .AddSingleton<TimeProvider>(new FakeTimeProvider(Now))
            .AddSingleton(options)
            .AddSingleton(orders)
            .BuildServiceProvider();
    }

    private static Snapshot With(JsonNode? orderId) =>
        new()
        {
            Machine = "orders",
            Version = 1,
            State = "Delivered",
            Context = new JsonObject { ["orderId"] = orderId },
        };

    private static async Task<(Facts Facts, AdvanceResult Result)> Send(
        BuiltMachine<WindowState, WindowTrigger> machine,
        JsonNode? orderId,
        ServiceProvider services
    )
    {
        var snapshot = With(orderId);
        var facts = await MoveFacts
            .Gather(
                machine,
                snapshot,
                "SendReturn",
                input: null,
                Ada,
                services,
                CancellationToken.None
            )
            .ConfigureAwait(false);
        return (facts, machine.Engine.Advance(snapshot, "SendReturn", input: null, facts));
    }

    [Test]
    public async Task The_delegate_is_given_the_parsed_field_and_the_owner_and_its_instant_is_written_in_utc()
    {
        var seen = new List<MachineLookupOwner>();
        await using var services = Services(seen);

        var (facts, result) = await Send(Closed, Known.ToString(), services).ConfigureAwait(false);

        facts
            .Lookups["orderedAt"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("2026-12-14T12:00:00.0000000Z");
        result.Should().BeOfType<AdvanceResult.Transitioned>();
        seen.Should().ContainSingle().Which.Should().Be(Ada);
    }

    [Test]
    public async Task An_order_the_delegate_cannot_find_fails_the_guard()
    {
        await using var services = Services();

        var (facts, result) = await Send(Closed, Guid.NewGuid().ToString(), services)
            .ConfigureAwait(false);

        facts.Lookups.Should().ContainKey("orderedAt").WhoseValue.Should().BeNull();
        result.Should().BeOfType<AdvanceResult.Rejected>();
    }

    [Test]
    public async Task An_order_the_delegate_cannot_find_passes_where_the_rule_lets_absent_through()
    {
        await using var services = Services();

        var (_, result) = await Send(Lenient, Guid.NewGuid().ToString(), services)
            .ConfigureAwait(false);

        result.Should().BeOfType<AdvanceResult.Transitioned>();
    }

    [Test]
    public async Task A_null_or_unparsable_field_runs_no_lookup_and_fails_even_an_absent_or_rule()
    {
        await using var services = Services();

        foreach (var orderId in new JsonNode?[] { null, JsonValue.Create("not-an-id") })
        {
            var (facts, result) = await Send(Lenient, orderId, services).ConfigureAwait(false);

            facts.Lookups.Should().NotContainKey("orderedAt");
            result.Should().BeOfType<AdvanceResult.Rejected>();
        }
    }

    [Test]
    public async Task A_lookup_the_host_never_registered_fails_the_move()
    {
        await using var services = new ServiceCollection()
            .AddSingleton(new StateMachineOptions())
            .BuildServiceProvider();

        var send = () => Send(Closed, Known.ToString(), services);

        await send.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*registers no delegate for it*");
    }

    [Test]
    public void A_lookup_given_a_field_its_state_does_not_hold_is_refused_at_build()
    {
        var m = new MachineBuilder<WindowState, WindowTrigger>();
        m.Id("orders")
            .Version(1)
            .StartsAt(WindowState.Delivered, () => new JsonObject())
            .LookupFrom("orderedAt", (OrderContext c) => c.OrderId);
        m.In(WindowState.Delivered)
            .Context()
            .On(WindowTrigger.SendReturn)
            .When(Lookup("orderedAt").Within(TimeSpan.FromDays(30)))
            .Because("The return window has closed.")
            .To(WindowState.Returning);
        m.In(WindowState.Returning).Context();

        var build = () => m.Build();

        build
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*'orderedAt' is given 'orderId', which the context of Delivered*");
    }

    [Test]
    public void A_lookup_is_registered_once()
    {
        var options = new StateMachineOptions().Lookup("orderedAt", () => 1);

        var again = () => options.Lookup("orderedAt", () => 2);

        again.Should().Throw<ArgumentException>().WithMessage("*registered already*");
    }
}

using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Extensions;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.StateMachine.Persistence.Decisions;
using Trax.StateMachine.Persistence.Integration.Fakes;

namespace Trax.StateMachine.Persistence.Integration;

/// <summary>
/// A host serves the decision a C# machine declares with <c>Decides</c> when <c>AddStateMachines</c> sees the machine,
/// because whether any machine decides chooses what the mediator's scan registers: the machine is built then, to read
/// its decisions into the catalog the decide train asks from. Enforces
/// <c>Trax.StateMachine/docs/adr/0006-a-csharp-decision-is-read-when-the-machines-are-registered.md</c>.
/// </summary>
[Property(
    "adr",
    "Trax.StateMachine/docs/adr/0006-a-csharp-decision-is-read-when-the-machines-are-registered.md"
)]
public class MachineDecidesRegistrationTests
{
    private const string Adr =
        "Trax.StateMachine/docs/adr/0006-a-csharp-decision-is-read-when-the-machines-are-registered.md";

    private static ServiceCollection Host(
        Action<IServiceCollection>? before = null,
        Action<StateMachineOptions>? options = null
    )
    {
        var services = new ServiceCollection();
        before?.Invoke(services);
        services.AddTrax(trax =>
            trax.AddEffects(e => e.UseInMemory())
                .AddStateMachines(options, typeof(SortingMachine).Assembly)
        );
        return services;
    }

    private static DecisionCatalog? Catalog(IServiceCollection services) =>
        services
            .Where(d => d.ServiceType == typeof(DecisionCatalog))
            .Select(d => d.ImplementationInstance)
            .OfType<DecisionCatalog>()
            .SingleOrDefault();

    [Test]
    public void A_machine_the_host_registers_before_AddStateMachines_has_its_decision_served()
    {
        var services = Host(s => s.AddSingleton<IMachine>(new SortingMachine(decides: true)));

        var decision = Catalog(services)
            .NotNull()
            .At(SortingMachine.MachineId, nameof(SortingState.Sorting))
            .NotNull();
        decision.Name.Should().Be("parcel-shelf");
        decision.About.Should().Be("label");
        decision.Decider.Should().Be("default");
        DecideTrainRegistration.Served(services).Should().BeTrue(Adr);
        services.Should().Contain(d => d.ServiceType == typeof(IDecideTrain), Adr);
    }

    [Test]
    public void A_host_whose_machines_decide_nothing_registers_no_decide_train()
    {
        var services = Host();

        Catalog(services).Should().BeNull(Adr);
        services.Should().NotContain(d => d.ServiceType == typeof(IDecideTrain), Adr);
    }

    [Test]
    public void A_machine_registered_after_AddStateMachines_is_read_too_late()
    {
        var services = Host();
        services.AddSingleton<IMachine>(new SortingMachine(decides: true));

        Catalog(services)
            .Should()
            .BeNull(
                "the machines are read when AddStateMachines runs, which is when the mediator's scan is chosen"
            );
    }

    [Test]
    public void A_machine_read_too_late_is_refused_at_startup_naming_its_decision()
    {
        var services = Host();
        services.AddSingleton<IMachine>(new SortingMachine(decides: true));
        using var provider = services.BuildServiceProvider();

        var problems = provider
            .GetServices<IMachine>()
            .SelectMany(m => InvokesStartupValidator.Problems(m, provider))
            .ToList();

        problems
            .Should()
            .Contain(
                p =>
                    p.StartsWith(
                        $"The machine '{SortingMachine.MachineId}' decides 'parcel-shelf' in Sorting, but "
                            + "AddStateMachines did not read it",
                        StringComparison.Ordinal
                    ) && p.Contains("before AddStateMachines(...)", StringComparison.Ordinal),
                Adr
            );
    }

    [Test]
    public void A_budget_may_name_a_CSharp_decision_without_ServeFeatures()
    {
        var act = () =>
            Host(
                s => s.AddSingleton<IMachine>(new SortingMachine(decides: true)),
                o => o.DecisionBudget(b => b.Decision("parcel-shelf", perOwner: 3))
            );

        act.Should().NotThrow(Adr);
    }

    [Test]
    public void A_budget_with_no_decision_anywhere_is_refused()
    {
        var act = () => Host(options: o => o.DecisionBudget(b => b.PerOwner = 3));

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*ServeFeatures was not called*");
    }
}

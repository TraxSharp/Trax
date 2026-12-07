using AwesomeAssertions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Persistence.Decisions;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// The catalog of the decisions a host serves refuses one that cannot be asked as a question, and says where it was
/// declared: in the host file, or by a C# machine's <c>Decides</c> in one of its states.
/// </summary>
public class DecisionCatalogTests
{
    // A decision Core cannot ask: it offers the same option twice.
    private static DeclaredDecision Unaskable() =>
        new(
            "widget-keep",
            "Should this widget request be kept?",
            DeclaredDecision.ChoiceKind,
            "text",
            [
                new DeclaredOption("Keep", "Keep it.", AtLeast: null, Costly: false),
                new DeclaredOption("Keep", "Keep it.", AtLeast: null, Costly: false),
            ],
            AtLeast: null,
            RefusesToGuess: false,
            EvalAtLeast: null,
            DeclaredDecision.DefaultDecider
        );

    [Test]
    public void A_decision_from_the_host_file_that_cannot_be_asked_is_refused_naming_the_host_file()
    {
        var act = () =>
            DecisionCatalog.Of([
                ("widget-review", "Reviewing", Unaskable(), DecisionSource.HostFile),
            ]);

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage(
                "The decision 'widget-keep' in the host file cannot be asked: it offers the option 'Keep' twice*"
            );
    }

    [Test]
    public void A_decision_a_CSharp_machine_declares_that_cannot_be_asked_is_refused_naming_the_machine_and_state()
    {
        var act = () =>
            DecisionCatalog.Of([("widget-review", "Reviewing", Unaskable(), DecisionSource.Code)]);

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage(
                "The decision 'widget-keep', declared by the C# machine 'widget-review' with Decides in its state "
                    + "Reviewing, cannot be asked: it offers the option 'Keep' twice*"
            );
    }
}

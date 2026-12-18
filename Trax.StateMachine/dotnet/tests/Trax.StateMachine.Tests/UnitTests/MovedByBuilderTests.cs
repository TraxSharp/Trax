using System.Text.Json.Nodes;
using AwesomeAssertions;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// <c>MovedBy</c> grants roles one trigger on every owner's instances. Each role must also read them (<c>ReadBy</c>),
/// since a move answers with the instance, and a system machine has no owner to move across: both refuse the build.
/// </summary>
public class MovedByBuilderTests
{
    private enum S
    {
        Open,
        Done,
    }

    private enum T
    {
        Finish,
    }

    private static MachineBuilder<S, T> Machine()
    {
        var m = new MachineBuilder<S, T>();
        m.Id("ticket").Version(1).StartsAt(S.Open, () => new JsonObject());
        m.In(S.Open).On(T.Finish).Requires("customer", "staff").To(S.Done);
        return m;
    }

    [Test]
    public void A_trigger_moved_by_a_reader_role_is_in_the_rules()
    {
        var m = Machine();
        m.ReadBy("staff").MovedBy(T.Finish, "staff");

        var rules = m.Build().Rules;

        rules.MovedBy.Should().ContainKey(nameof(T.Finish));
        rules
            .MovedBy[nameof(T.Finish)]
            .RoleSets.Should()
            .ContainSingle()
            .Which.Should()
            .Equal("staff");
    }

    [Test]
    public void A_mover_that_is_not_a_reader_refuses_the_build()
    {
        var m = Machine();
        m.ReadBy("support").MovedBy(T.Finish, "staff");

        var build = () => m.Build();

        build
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*MovedBy(Finish) names the role 'staff', which ReadBy does not*");
    }

    [Test]
    public void A_system_machine_moved_by_a_role_refuses_the_build()
    {
        var m = new MachineBuilder<S, T>();
        m.Id("ticket").Version(1).SystemOwned().StartsAt(S.Open, () => new JsonObject());
        m.In(S.Open).On(T.Finish).To(S.Done);
        m.MovedBy(T.Finish, "staff");

        var build = () => m.Build();

        build
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*system-owned and declares MovedBy*");
    }
}

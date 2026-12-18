using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Tests.Fakes;
using static Trax.StateMachine.Rules;
using static Trax.StateMachine.Tests.Fakes.BasketMachines;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// The builder's shorthand writes less and builds the same machine: the checkout written with it exports the IR the
/// long form does, byte for byte, and what the shorthand matches by name is refused at build when the name is wrong.
/// </summary>
public class MachineShorthandTests
{
    [Test]
    public void The_shorthand_exports_the_same_ir_as_the_long_form()
    {
        var shorthand = IrExporter.Export(Short());

        shorthand.Should().Be(IrExporter.Export(Long()));
        JsonNode.Parse(shorthand).NotNull()["differential"].Should().NotBeNull();
    }

    [Test]
    public void A_train_that_takes_context_fields_gets_the_input_the_long_form_builds()
    {
        var cart = new JsonObject
        {
            ["lines"] = new JsonArray(new JsonObject { ["sku"] = "MUG", ["quantity"] = 2 }),
            ["address"] = "1 Main St",
            ["giftMessage"] = "Hi",
        };

        var taken = Short().Invokes[BasketState.Placing].CreateInput(cart, null);
        var built = Long().Invokes[BasketState.Placing].CreateInput(cart, null);

        taken.Should().BeOfType<PlaceInput>();
        JsonSerializer.Serialize(taken).Should().Be(JsonSerializer.Serialize(built));
    }

    [Test]
    public void Absent_or_is_the_rule_or_the_field_missing()
    {
        Input((AddressInput i) => i.GiftMessage)
            .AbsentOr()
            .LengthAtMost(20)
            .Should()
            .BeEquivalentTo<Rule>(
                new Rule.Any([
                    new Rule.Absent(RuleSource.Input, "giftMessage"),
                    new Rule.Length(RuleSource.Input, "giftMessage", CompareOp.LessOrEqual, 20),
                ]),
                o => o.PreferringRuntimeMemberTypes()
            );
    }

    // A one-state machine that invokes the train with what configure says it takes.
    private static MachineBuilder<BasketState, BasketTrigger> Placing(
        Func<
            IInvokeInputBuilder<BasketState, BasketTrigger>,
            IInvokeBuilder<BasketState, BasketTrigger>
        > takes
    )
    {
        var m = new MachineBuilder<BasketState, BasketTrigger>();
        m.Id("basket")
            .Version(1)
            .StartsAt(BasketState.Cart, () => new JsonObject())
            .Context<CartContext>();
        m.In(BasketState.Cart).On(BasketTrigger.Place).To(BasketState.Placing);
        takes(m.In(BasketState.Placing).Invokes<IPlaceBasketTrain>())
            .OnDone(BasketState.Placed)
            .OnFailed(BasketState.Failed)
            .OnCancelled(BasketState.Failed);
        return m;
    }

    [Test]
    public void Takes_naming_no_context_field_fails_at_build()
    {
        var m = Placing(i => i.Takes((PlaceInput p) => p.Lines, p => p.Address));
        m.In(BasketState.Placing).Context<AddressInput>();

        var build = () => m.Build();

        build
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*takes 'lines', which is not a field of its context (AddressInput)*");
    }

    [Test]
    public void Takes_leaving_out_a_field_the_input_needs_fails_at_build()
    {
        var build = () => Placing(i => i.Takes((CartContext c) => c.Lines)).Build();

        build
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*whose input PlaceInput needs 'address', and Takes does not name it*");
    }

    [Test]
    public void Takes_a_field_the_input_does_not_have_fails_at_build()
    {
        var build = () =>
            Placing(i => i.Takes((CartContext c) => c.Lines, c => c.Address, c => c.GiftMessage))
                .Build();

        build
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*takes 'giftMessage', which its input PlaceInput does not have*");
    }

    [Test]
    public void Invokes_without_takes_fails_at_build()
    {
        var m = new MachineBuilder<BasketState, BasketTrigger>();
        m.Id("basket")
            .Version(1)
            .StartsAt(BasketState.Cart, () => new JsonObject())
            .Context<CartContext>();
        m.In(BasketState.Placing).Invokes<IPlaceBasketTrain>();

        var build = () => m.Build();

        build.Should().Throw<InvalidOperationException>().WithMessage("*never says what it takes*");
    }

    [Test]
    public void Set_from_input_naming_a_field_the_input_lacks_fails_at_build()
    {
        var m = new MachineBuilder<BasketState, BasketTrigger>();
        m.Id("basket")
            .Version(1)
            .StartsAt(BasketState.Cart, () => new JsonObject())
            .Context<CartContext>();
        m.In(BasketState.Cart)
            .On(BasketTrigger.SetLines)
            .WithInput<LinesInput>()
            .Reduce(SetFromInput((CartContext c) => c.Address))
            .To(BasketState.Cart);

        var build = () => m.Build();

        build
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*sets 'address' from its input, and LinesInput has no field 'address'*");
    }

    [Test]
    public void Set_from_input_names_at_least_one_field()
    {
        var copyAll = () => SetFromInput<CartContext>();

        copyAll.Should().Throw<ArgumentException>().WithMessage("*never copies the whole input*");
    }

    [Test]
    public void A_state_with_its_own_context_keeps_it_over_the_default()
    {
        var ir = JsonNode.Parse(IrExporter.Export(Short())).NotNull();

        var context = ir["context"].NotNull();
        context["Placed"].NotNull().ToJsonString().Should().Contain("orderId");
        context["Failed"].NotNull().ToJsonString().Should().NotContain("orderId");
        context["Failed"].NotNull().ToJsonString().Should().Contain("giftMessage");
    }
}

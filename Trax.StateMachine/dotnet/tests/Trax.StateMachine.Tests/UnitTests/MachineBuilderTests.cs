using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Decisions;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Persistence.Decisions;
using Trax.Testing;
using DescriptionAttribute = System.ComponentModel.DescriptionAttribute;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// Direct coverage of the fluent builder's branches the checkout machine does not exercise: the two
/// Build() validation throws, MigrateFrom, the default effect-key prefix, a transition with no guard or
/// reducer, and a machine with no committed states or effects.
/// </summary>
public class MachineBuilderTests
{
    private enum S
    {
        A,
        B,
        C,
    }

    private enum T
    {
        Go,
        Other,
    }

    private interface IFakeEffect;

    private static BuiltMachine<S, T> Minimal()
    {
        var b = new MachineBuilder<S, T>();
        b.Id("m").StartsAt(S.A, () => new JsonObject());
        b.In(S.A).On(T.Go).To(S.B);
        return b.Build();
    }

    [Test]
    public void Build_without_an_id_throws_a_helpful_error()
    {
        var b = new MachineBuilder<S, T>();
        b.StartsAt(S.A, () => new JsonObject());

        var act = () => b.Build();

        act.Should().Throw<InvalidOperationException>().WithMessage("*Id(*");
    }

    [Test]
    public void Build_without_a_start_state_throws_a_helpful_error()
    {
        var b = new MachineBuilder<S, T>();
        b.Id("m");

        var act = () => b.Build();

        act.Should().Throw<InvalidOperationException>().WithMessage("*StartsAt(*");
    }

    [Test]
    public void A_transition_without_a_guard_or_reducer_carries_the_context_forward()
    {
        var built = Minimal();
        var snapshot = built.Engine.Definition.CreateInitialSnapshot() with
        {
            Context = new JsonObject { ["x"] = 1 },
        };

        var result = built.Engine.Advance(snapshot, "Go");

        result
            .Should()
            .BeOfType<AdvanceResult.Transitioned>()
            .Which.Snapshot.Context["x"]
            .NotNull()
            .GetValue<int>()
            .Should()
            .Be(1);
    }

    [Test]
    public void A_machine_with_no_committed_states_or_effects_reports_empty_metadata()
    {
        var built = Minimal();

        built.CommittedStates.Should().BeEmpty();
        built.Effects.Should().BeEmpty();
    }

    [Test]
    public void RunsOnce_without_an_explicit_key_prefix_defaults_to_id_and_trigger()
    {
        var b = new MachineBuilder<S, T>();
        b.Id("m").StartsAt(S.A, () => new JsonObject());
        b.In(S.A).On(T.Go).RunsOnce<IFakeEffect>().To(S.B);

        var built = b.Build();

        built.Effects.Should().ContainSingle();
        built.Effects[0].KeyPrefix.Should().Be("m:Go");
        built.Effects[0].EffectType.Should().Be<IFakeEffect>();
    }

    [Test]
    public void MigrateFrom_upgrades_an_older_snapshot_on_rehydrate()
    {
        var b = new MachineBuilder<S, T>();
        b.Id("m").Version(2).StartsAt(S.A, () => new JsonObject());
        b.In(S.A).On(T.Go).To(S.B);
        b.MigrateFrom(
            1,
            (state, ctx) =>
            {
                var next = (JsonObject)ctx.DeepClone();
                next["migrated"] = true;
                return new MigrationResult(state, next);
            }
        );
        var built = b.Build();

        var result = built.Engine.Rehydrate(
            "{\"machine\":\"m\",\"version\":1,\"state\":\"A\",\"context\":{}}"
        );

        var ok = result.Should().BeOfType<RehydrationResult.Ok>().Which;
        ok.Snapshot.Version.Should().Be(2);
        ok.Snapshot.Context["migrated"].NotNull().GetValue<bool>().Should().BeTrue();
    }

    [TestCase("")]
    [TestCase("../x")]
    [TestCase("Checkout")]
    [TestCase("check_out")]
    [TestCase("check--out")]
    [TestCase("-checkout")]
    [TestCase("checkout-")]
    [TestCase("1checkout")]
    [TestCase("checkout\n")]
    public void Id_refuses_an_id_that_is_not_kebab_case(string id)
    {
        var b = new MachineBuilder<S, T>();

        var act = () => b.Id(id);

        act.Should().Throw<ArgumentException>().WithMessage("*kebab-case*");
    }

    [Test]
    public void Id_refuses_a_null_id()
    {
        var b = new MachineBuilder<S, T>();

        var act = () => b.Id(Null.Of<string>());

        act.Should().Throw<ArgumentException>();
    }

    [TestCase("m")]
    [TestCase("checkout")]
    [TestCase("turnstile-two")]
    [TestCase("a1-b2-c3")]
    public void Id_accepts_a_kebab_case_id(string id)
    {
        var b = new MachineBuilder<S, T>();
        b.Id(id).StartsAt(S.A, () => new JsonObject());

        b.Build().Definition.Id.Should().Be(id);
    }

    [Test]
    public void Build_refuses_a_machine_that_binds_more_than_one_effect()
    {
        var b = new MachineBuilder<S, T>();
        b.Id("m").StartsAt(S.A, () => new JsonObject());
        b.In(S.A).On(T.Go).RunsOnce<IFakeEffect>().To(S.B);
        b.In(S.B).On(T.Go).RunsOnce<IFakeEffect>("other").To(S.A);

        var act = () => b.Build();

        act.Should().Throw<InvalidOperationException>().WithMessage("*RunsOnce*one*");
    }

    [Test]
    public void Build_refuses_a_second_edge_into_an_effects_target_state()
    {
        var b = new MachineBuilder<S, T>();
        b.Id("m").StartsAt(S.A, () => new JsonObject());
        b.In(S.A).On(T.Go).RunsOnce<IFakeEffect>().To(S.B).On(T.Other).To(S.B);

        var act = () => b.Build();

        act.Should().Throw<InvalidOperationException>().WithMessage("*B*effect*");
    }

    [Test]
    public void A_trigger_bound_with_RunsOnce_on_one_edge_and_plain_on_another_is_refused()
    {
        var b = new MachineBuilder<S, T>();
        b.Id("m").StartsAt(S.A, () => new JsonObject());
        b.In(S.A).On(T.Go).RunsOnce<IFakeEffect>().To(S.B);
        b.In(S.B).On(T.Go).To(S.C);

        var act = () => b.Build();

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage(
                "*sends Go on B -> C*effect*A -> B*The trigger an effect is bound to is sent on that edge only*"
            );
    }

    [Test]
    public void Build_accepts_a_self_loop_on_an_effects_target_state()
    {
        var b = new MachineBuilder<S, T>();
        b.Id("m").StartsAt(S.A, () => new JsonObject());
        b.In(S.A).On(T.Go).RunsOnce<IFakeEffect>().To(S.B);
        b.In(S.B).On(T.Other).To(S.B);

        b.Build().Effects.Should().ContainSingle();
    }

    [Asks("Should this widget request be kept?", Key = "widget-keep")]
    private enum Verdict
    {
        [Description("The request names a widget and says what it is for.")]
        Keep,

        [Description("The request is empty or not about a widget.")]
        Drop,
    }

    private enum R
    {
        New,
        Reviewing,
        Kept,
        Dropped,
        Unsure,
        Stuck,
        CalledOff,
        Escalated,
    }

    private static MachineBuilder<R, T> Deciding(
        Action<IDecidesBuilder<R, Verdict>>? outcomes = null
    )
    {
        var b = new MachineBuilder<R, T> { DecisionTrain = DecisionTrain.Instance };
        b.Id("widget-review").StartsAt(R.New, () => new JsonObject());
        b.In(R.New).On(T.Go).To(R.Reviewing);
        b.Decides<Verdict>(
            R.Reviewing,
            outcomes
                ?? (
                    d =>
                        d.About((Note n) => n.Text)
                            .On(Verdict.Keep, R.Kept)
                            .On(Verdict.Drop, R.Dropped)
                            .Unsure(R.Unsure)
                            .Failed(R.Stuck)
                            .Cancelled(R.CalledOff)
                )
        );
        return b;
    }

    private sealed record Note(string Text);

    private sealed record Wrapped(Note Inner);

    private static Snapshot Reviewing() =>
        new()
        {
            Machine = "widget-review",
            Version = 1,
            State = nameof(R.Reviewing),
            Context = new JsonObject { ["text"] = "twelve blue widgets" },
        };

    [Test]
    public void A_state_that_decides_runs_the_decide_train_on_the_judged_field_alone()
    {
        var built = Deciding().Build();

        var invoke = built.Invokes[R.Reviewing];
        invoke.TrainType.Should().Be(typeof(IDecideTrain));
        invoke
            .CreateInput(new JsonObject { ["text"] = "twelve blue widgets", ["other"] = 1 }, "u")
            .Should()
            .Be(
                new DecisionAsking(
                    "widget-review",
                    "Reviewing",
                    "widget-keep",
                    "twelve blue widgets"
                )
            );
        var decision = built.Decisions[R.Reviewing];
        decision.Question.Should().Be("Should this widget request be kept?");
        decision.Options.Select(o => o.Name).Should().Equal("Keep", "Drop");
        decision.Decider.Should().Be("default");
    }

    [Test]
    public void Each_answer_fires_its_outcome_and_a_failure_the_failed_one()
    {
        var engine = Deciding().Build().Engine;
        string Taken(InvokeOutcome outcome) =>
            engine
                .ApplyOutcome(Reviewing(), outcome)
                .Should()
                .BeOfType<AdvanceResult.Transitioned>()
                .Subject.Snapshot.State;

        Taken(new InvokeOutcome.Done(new JsonObject { ["choice"] = "Keep", ["confidence"] = 0.9 }))
            .Should()
            .Be(nameof(R.Kept));
        Taken(new InvokeOutcome.Done(new JsonObject { ["choice"] = "Drop", ["confidence"] = 0.9 }))
            .Should()
            .Be(nameof(R.Dropped));
        Taken(new InvokeOutcome.Done(new JsonObject { ["choice"] = null, ["confidence"] = 0.2 }))
            .Should()
            .Be(nameof(R.Unsure));
        Taken(new InvokeOutcome.Failed()).Should().Be(nameof(R.Stuck));
        Taken(new InvokeOutcome.Cancelled()).Should().Be(nameof(R.CalledOff));
    }

    [Test]
    public void A_decision_with_an_answer_that_goes_nowhere_is_refused()
    {
        var act = () =>
            Deciding(d =>
                d.About((Note n) => n.Text)
                    .On(Verdict.Keep, R.Kept)
                    .Unsure(R.Unsure)
                    .Failed(R.Stuck)
                    .Cancelled(R.CalledOff)
            );

        act.Should().Throw<ArgumentException>().WithMessage("*no On(Verdict.Drop*");
    }

    // A context a deciding state may declare that holds none of the fields the decisions below read.
    private sealed record Tally(double Total);

    private static MachineBuilder<R, T> DecidingIn<TContext>(
        Action<IDecidesBuilder<R, Verdict>> outcomes
    )
    {
        var b = new MachineBuilder<R, T> { DecisionTrain = DecisionTrain.Instance };
        b.Id("widget-review").StartsAt(R.New, () => new JsonObject());
        b.In(R.New).On(T.Go).To(R.Reviewing);
        b.In(R.Reviewing).Context<TContext>();
        b.Decides<Verdict>(R.Reviewing, outcomes);
        return b;
    }

    [Test]
    public void A_decision_about_a_field_its_states_context_does_not_have_is_refused_when_built()
    {
        var b = DecidingIn<Tally>(d =>
            d.About((Note n) => n.Text)
                .On(Verdict.Keep, R.Kept)
                .On(Verdict.Drop, R.Dropped)
                .Unsure(R.Unsure)
                .Failed(R.Stuck)
                .Cancelled(R.CalledOff)
        );

        var act = () => b.Build();

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage(
                "*'widget-keep' judges 'text', which is not a context field of Reviewing (Tally)*"
            );
    }

    [Test]
    public void An_outcome_whose_when_reads_a_field_its_states_context_does_not_have_is_refused_when_built()
    {
        var b = DecidingIn<Note>(d =>
            d.About((Note n) => n.Text)
                .On(Verdict.Keep, R.Kept, when: Rules.Field((Order o) => o.Known).IsTrue())
                .On(Verdict.Keep, R.Escalated)
                .On(Verdict.Drop, R.Dropped)
                .Unsure(R.Unsure)
                .Failed(R.Stuck)
                .Cancelled(R.CalledOff)
        );

        var act = () => b.Build();

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage(
                "*the when of On(Verdict.Keep, ...) reads 'known', which is not a context field of Reviewing (Note)*"
            );
    }

    [Test]
    public void A_decision_about_a_nested_field_is_refused_where_it_is_declared()
    {
        var act = () =>
            DecidingIn<Tally>(d =>
                    d.About((Wrapped w) => w.Inner.Text)
                        .On(Verdict.Keep, R.Kept)
                        .On(Verdict.Drop, R.Dropped)
                        .Unsure(R.Unsure)
                        .Failed(R.Stuck)
                        .Cancelled(R.CalledOff)
                )
                .Build();

        act.Should()
            .Throw<ArgumentException>()
            .WithMessage("*About(...) takes a top-level field of the context*w.Inner.Text*");
    }

    [Test]
    public void A_decision_whose_fields_its_states_context_has_is_built()
    {
        var b = DecidingIn<Order>(d =>
            d.About((Order o) => o.Text)
                .On(Verdict.Keep, R.Kept, when: Rules.Field((Order o) => o.Known).IsTrue())
                .On(Verdict.Keep, R.Escalated)
                .On(Verdict.Drop, R.Dropped)
                .Unsure(R.Unsure)
                .Failed(R.Stuck)
                .Cancelled(R.CalledOff)
        );

        b.Build().Decisions[R.Reviewing].About.Should().Be("text");
    }

    [Test]
    public void A_second_EvalAtLeast_on_one_decision_is_refused()
    {
        var act = () =>
            Deciding(d =>
                d.About((Note n) => n.Text)
                    .On(Verdict.Keep, R.Kept)
                    .On(Verdict.Drop, R.Dropped)
                    .EvalAtLeast(0.8)
                    .EvalAtLeast(0.9)
                    .Unsure(R.Unsure)
                    .Failed(R.Stuck)
                    .Cancelled(R.CalledOff)
            );

        act.Should()
            .Throw<ArgumentException>()
            .WithMessage("*EvalAtLeast(...) is already given, and is given once*");
    }

    [Asks("  ", Key = "widget-blank")]
    private enum Blank
    {
        [Description("The request names a widget.")]
        Keep,

        [Description("The request does not.")]
        Drop,
    }

    [Test]
    public void A_decision_whose_question_is_blank_is_refused()
    {
        var b = new MachineBuilder<R, T> { DecisionTrain = DecisionTrain.Instance };
        b.Id("widget-review").StartsAt(R.New, () => new JsonObject());

        var act = () =>
            b.Decides<Blank>(
                R.Reviewing,
                d =>
                    d.About((Note n) => n.Text)
                        .On(Blank.Keep, R.Kept)
                        .On(Blank.Drop, R.Dropped)
                        .Unsure(R.Unsure)
                        .Failed(R.Stuck)
                        .Cancelled(R.CalledOff)
            );

        act.Should()
            .Throw<ArgumentException>()
            .WithMessage("*the question of Blank is blank*say what is being judged*");
    }

    [Asks("Is this widget request one to keep?", Key = "widget-long")]
    private enum Long
    {
        [Description("The request names a widget.")]
        Keep,

        [Description(
            "The request does not name a widget, and goes on for far longer than a name may."
        )]
        TheRequestDoesNotNameAWidgetAndItsNameGoesOnForFarLongerThanTheOneHundredCharactersAnOptionsNameMayHave,
    }

    [Test]
    public void A_decision_with_an_answer_whose_name_is_not_an_option_name_is_refused()
    {
        var b = new MachineBuilder<R, T> { DecisionTrain = DecisionTrain.Instance };
        b.Id("widget-review").StartsAt(R.New, () => new JsonObject());

        var act = () =>
            b.Decides<Long>(
                R.Reviewing,
                d =>
                    d.About((Note n) => n.Text)
                        .On(Long.Keep, R.Kept)
                        .On(
                            Long.TheRequestDoesNotNameAWidgetAndItsNameGoesOnForFarLongerThanTheOneHundredCharactersAnOptionsNameMayHave,
                            R.Dropped
                        )
                        .Unsure(R.Unsure)
                        .Failed(R.Stuck)
                        .Cancelled(R.CalledOff)
            );

        act.Should()
            .Throw<ArgumentException>()
            .WithMessage(
                "*Long.TheRequestDoesNotNameAWidget* is not 1 to 100 ASCII letters, digits, '_', '-' or '.'*"
            );
    }

    [Test]
    public void A_bare_builder_refuses_Decides()
    {
        var b = new MachineBuilder<R, T>();

        var act = () => b.Decides<Verdict>(R.Reviewing, _ => { });

        act.Should().Throw<NotSupportedException>().WithMessage("*Machine<TState, TTrigger>*");
    }

    [Asks(
        "Does this widget request need an answer today?",
        Key = "widget-urgent",
        Yes = "The request names a deadline today.",
        No = "The request can wait."
    )]
    private sealed record Urgent;

    [Asks("How large is this widget order?", Key = "widget-size")]
    private enum Size
    {
        [Description("A thousand widgets or more.")]
        Bulk = 2,

        [Description("A handful of widgets.")]
        Few = 0,

        [Description("A few boxes of widgets.")]
        Some = 1,
    }

    // A widget request with what the outcomes read beside the judged note.
    private sealed record Order(string Text, double Total, bool Known);

    private static MachineBuilder<R, T> Built(Action<MachineBuilder<R, T>> decide)
    {
        var b = new MachineBuilder<R, T> { DecisionTrain = DecisionTrain.Instance };
        b.Id("widget-review").StartsAt(R.New, () => new JsonObject());
        b.In(R.New).On(T.Go).To(R.Reviewing);
        decide(b);
        return b;
    }

    // The state an answer takes the machine to from Reviewing, with the context the outcome reads.
    private static string Answered(
        MachineBuilder<R, T> b,
        string? choice,
        JsonObject? context = null
    )
    {
        var snapshot = Reviewing() with { Context = context ?? new JsonObject { ["text"] = "x" } };
        return b.Build()
            .Engine.ApplyOutcome(
                snapshot,
                new InvokeOutcome.Done(new JsonObject { ["choice"] = choice, ["confidence"] = 0.9 })
            )
            .Should()
            .BeOfType<AdvanceResult.Transitioned>()
            .Subject.Snapshot.State;
    }

    [Test]
    public void A_yes_or_no_decision_takes_the_outcome_of_its_answer_as_a_lexicon_one_does()
    {
        var b = Built(m =>
            m.DecidesYesNo<Urgent>(
                R.Reviewing,
                d =>
                    d.About((Note n) => n.Text)
                        .On(YesNo.Yes, R.Kept)
                        .On(YesNo.No, R.Dropped)
                        .AtLeast(YesNo.Yes, 0.8)
                        .Unsure(R.Unsure)
                        .Failed(R.Stuck)
                        .Cancelled(R.CalledOff)
            )
        );

        Answered(b, "Yes").Should().Be(nameof(R.Kept));
        Answered(b, "No").Should().Be(nameof(R.Dropped));
        Answered(b, choice: null).Should().Be(nameof(R.Unsure));
        b.Build()
            .Decisions[R.Reviewing]
            .ToJson(named: false)
            .ToJsonString()
            .Should()
            .Be(
                new JsonObject
                {
                    ["question"] = "Does this widget request need an answer today?",
                    ["kind"] = "yesNo",
                    ["about"] = "text",
                    ["options"] = new JsonArray(
                        new JsonObject
                        {
                            ["name"] = "Yes",
                            ["description"] = "The request names a deadline today.",
                            ["atLeast"] = 0.8,
                        },
                        new JsonObject
                        {
                            ["name"] = "No",
                            ["description"] = "The request can wait.",
                        }
                    ),
                    ["decider"] = "default",
                }.ToJsonString(),
                "it is the decision a lexicon's 'Decision: widget-urgent \"...\" yes or no' declares"
            );
    }

    [Test]
    public void A_score_decision_lists_its_levels_lowest_first_with_their_bars()
    {
        var b = Built(m =>
            m.DecidesScore<Size>(
                R.Reviewing,
                d =>
                    d.About((Note n) => n.Text)
                        .On(Size.Few, R.Dropped)
                        .On(Size.Some, R.Kept)
                        .On(Size.Bulk, R.Escalated)
                        .AtLeast(Size.Bulk, 0.9)
                        .Unsure(R.Unsure)
                        .Failed(R.Stuck)
                        .Cancelled(R.CalledOff)
            )
        );

        Answered(b, "Bulk").Should().Be(nameof(R.Escalated));
        Answered(b, "Some").Should().Be(nameof(R.Kept));
        var decision = b.Build().Decisions[R.Reviewing];
        decision.Kind.Should().Be("score");
        decision.Options.Select(o => o.Name).Should().Equal("Few", "Some", "Bulk");
        decision.Options.Select(o => o.AtLeast).Should().Equal(null, null, 0.9);
    }

    [Test]
    public void An_outcome_with_a_when_of_its_own_is_taken_only_where_the_context_agrees()
    {
        var b = Built(m =>
            m.Decides<Verdict>(
                R.Reviewing,
                d =>
                    d.About((Order o) => o.Text)
                        .On(Verdict.Keep, R.Kept, when: Rules.Field((Order o) => o.Known).IsTrue())
                        .On(Verdict.Keep, R.Escalated)
                        .On(Verdict.Drop, R.Dropped)
                        .Unsure(R.Unsure)
                        .Failed(R.Stuck)
                        .Cancelled(R.CalledOff)
            )
        );

        Answered(b, "Keep", new JsonObject { ["text"] = "x", ["known"] = true })
            .Should()
            .Be(nameof(R.Kept));
        Answered(b, "Keep", new JsonObject { ["text"] = "x", ["known"] = false })
            .Should()
            .Be(nameof(R.Escalated));
    }

    [Test]
    public void A_costly_answer_is_taken_only_where_the_context_agrees()
    {
        var b = Built(m =>
            m.Decides<Verdict>(
                R.Reviewing,
                d =>
                    d.About((Order o) => o.Text)
                        .Costly(Verdict.Keep)
                        .On(
                            Verdict.Keep,
                            R.Kept,
                            when: Rules.Field((Order o) => o.Total).AtMost(200)
                        )
                        .On(
                            Verdict.Keep,
                            R.Escalated,
                            when: Rules.Field((Order o) => o.Total).GreaterThan(200)
                        )
                        .On(Verdict.Drop, R.Dropped)
                        .Unsure(R.Unsure)
                        .Failed(R.Stuck)
                        .Cancelled(R.CalledOff)
            )
        );

        Answered(b, "Keep", new JsonObject { ["text"] = "x", ["total"] = 120 })
            .Should()
            .Be(nameof(R.Kept));
        Answered(b, "Keep", new JsonObject { ["text"] = "x", ["total"] = 900 })
            .Should()
            .Be(nameof(R.Escalated));
        b.Build().Decisions[R.Reviewing].Options[0].Costly.Should().BeTrue();
    }

    [Test]
    public void A_costly_answer_taken_on_the_deciders_word_alone_is_refused()
    {
        var act = () =>
            Built(m =>
                m.Decides<Verdict>(
                    R.Reviewing,
                    d =>
                        d.About((Order o) => o.Text)
                            .Costly(Verdict.Keep)
                            .On(Verdict.Keep, R.Kept)
                            .On(Verdict.Drop, R.Dropped)
                            .Unsure(R.Unsure)
                            .Failed(R.Stuck)
                            .Cancelled(R.CalledOff)
                )
            );

        act.Should().Throw<ArgumentException>().WithMessage("*Keep*costly*decider's answer alone*");
    }

    [Test]
    public void A_costly_answer_with_no_outcome_for_when_its_rule_fails_is_refused()
    {
        var act = () =>
            Built(m =>
                m.Decides<Verdict>(
                    R.Reviewing,
                    d =>
                        d.About((Order o) => o.Text)
                            .Costly(Verdict.Keep)
                            .On(
                                Verdict.Keep,
                                R.Kept,
                                when: Rules.Field((Order o) => o.Total).AtMost(200)
                            )
                            .On(Verdict.Drop, R.Dropped)
                            .Unsure(R.Unsure)
                            .Failed(R.Stuck)
                            .Cancelled(R.CalledOff)
                )
            );

        act.Should().Throw<ArgumentException>().WithMessage("*Keep*costly*when this rule fails*");
    }

    [Test]
    public void An_outcome_whose_when_reads_the_answer_is_refused()
    {
        var act = () =>
            Deciding(d =>
                d.About((Note n) => n.Text)
                    .On(
                        Verdict.Keep,
                        R.Kept,
                        when: Rules.Input((DecisionChosen c) => c.Confidence).AtLeast(0.5)
                    )
                    .On(Verdict.Drop, R.Dropped)
                    .Unsure(R.Unsure)
                    .Failed(R.Stuck)
                    .Cancelled(R.CalledOff)
            );

        act.Should().Throw<ArgumentException>().WithMessage("*reads the context*");
    }

    // The widget-size decision and a machine that makes it, as a lexicon writes them: an eval floor, and one outcome for
    // two levels.
    private const string SizeLexicon = """
        Version: 1

        Actor: customer "a customer"
          Any signed-in

        Decision: widget-size "How large is this widget order?" on a scale
          About: text
          Level: Few  "A handful of widgets."
          Level: Some "A few boxes of widgets."
          Level: Bulk "A thousand widgets or more."
          Eval: at least 0.9

        Machine: widget-review
          Owned by: customer
          Started by: "has a request"
          Context: text is a string
          State: New       "is new"
          State: Reviewing "is being reviewed"
          State: Dropped   "is dropped"
          State: Escalated "is escalated"
          State: Unsure    "is unsure"
          State: Stuck     "is stuck"
          Trigger: Go "sends {subject}"

          Decides: widget-size in Reviewing
            Outcome: "the order is small"       when Few or Some
            Outcome: "the order is bulk"        when Bulk
            Outcome: "the sizing is unsure"     when unsure
            Outcome: "the sizing fails"         when it fails
            Outcome: "the sizing is called off" when it is called off
        """;

    private static MachineBuilder<R, T> Sized(Action<IDecidesBuilder<R, Size>>? extra = null) =>
        Built(m =>
            m.DecidesScore<Size>(
                R.Reviewing,
                d =>
                {
                    d.About((Note n) => n.Text)
                        .On([Size.Few, Size.Some], R.Dropped)
                        .On(Size.Bulk, R.Escalated)
                        .Unsure(R.Unsure)
                        .Failed(R.Stuck)
                        .Cancelled(R.CalledOff);
                    extra?.Invoke(d);
                }
            )
        );

    private static Glossary SizeGlossary()
    {
        var reading = Lexicon.Read("widgets.lexicon", SizeLexicon);
        reading.Problems.Should().BeEmpty();
        return Glossary.Read(reading.Json.NotNull());
    }

    [Test]
    public void An_eval_floor_is_the_one_a_lexicons_Eval_at_least_declares()
    {
        var decision = Sized(d => d.EvalAtLeast(0.9)).Build().Decisions[R.Reviewing];

        decision.EvalAtLeast.Should().Be(0.9);
        decision
            .ToJson(named: true)
            .ToJsonString()
            .Should()
            .Be(
                SizeGlossary().Decisions["widget-size"].ToJson(named: true).ToJsonString(),
                "it is the decision 'Eval: at least 0.9' declares"
            );
    }

    [Test]
    public void An_eval_floor_out_of_range_is_refused_as_the_lexicon_refuses_it()
    {
        foreach (var floor in new[] { -0.1, 1.5, double.NaN })
        {
            var act = () => Sized(d => d.EvalAtLeast(floor));

            act.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*from 0 to 1*");
        }
    }

    [Test]
    public void One_outcome_for_two_answers_is_taken_on_either_as_a_lexicons_when_A_or_B_is()
    {
        var b = Sized();

        Answered(b, "Few").Should().Be(nameof(R.Dropped));
        Answered(b, "Some").Should().Be(nameof(R.Dropped));
        Answered(b, "Bulk").Should().Be(nameof(R.Escalated));
        var outcomes = SizeGlossary().Machines["widget-review"].Invokes["Reviewing"].Outcomes;
        var done = b.Build().Invokes[R.Reviewing].Done;
        JsonNode
            .DeepEquals(
                IrExporter.WriteRule(done[0].Guard.NotNull()),
                outcomes["the order is small"].When
            )
            .Should()
            .BeTrue("'when Few or Some' is one rule on either answer");
        JsonNode
            .DeepEquals(
                IrExporter.WriteRule(done[1].Guard.NotNull()),
                outcomes["the order is bulk"].When
            )
            .Should()
            .BeTrue();
    }

    [Test]
    public void An_outcome_for_no_answers_is_refused()
    {
        var act = () =>
            Built(m =>
                m.DecidesScore<Size>(
                    R.Reviewing,
                    d =>
                        d.About((Note n) => n.Text)
                            .On([], R.Dropped)
                            .On(Size.Few, R.Dropped)
                            .On(Size.Some, R.Dropped)
                            .On(Size.Bulk, R.Escalated)
                            .Unsure(R.Unsure)
                            .Failed(R.Stuck)
                            .Cancelled(R.CalledOff)
                )
            );

        act.Should().Throw<ArgumentException>().WithMessage("*On([], ...) takes no answer*");
    }

    [Test]
    public void An_outcome_that_names_an_answer_twice_is_refused()
    {
        var act = () =>
            Built(m =>
                m.DecidesScore<Size>(
                    R.Reviewing,
                    d =>
                        d.About((Note n) => n.Text)
                            .On([Size.Few, Size.Some, Size.Few], R.Dropped)
                            .On(Size.Bulk, R.Escalated)
                            .Unsure(R.Unsure)
                            .Failed(R.Stuck)
                            .Cancelled(R.CalledOff)
                )
            );

        act.Should().Throw<ArgumentException>().WithMessage("*names Size.Few twice*");
    }

    [Test]
    public void An_outcome_for_several_answers_that_names_one_not_given_is_refused()
    {
        var act = () =>
            Built(m =>
                m.DecidesScore<Size>(
                    R.Reviewing,
                    d =>
                        d.About((Note n) => n.Text)
                            .On([Size.Few, Size.Some, (Size)7], R.Dropped)
                            .On(Size.Bulk, R.Escalated)
                            .Unsure(R.Unsure)
                            .Failed(R.Stuck)
                            .Cancelled(R.CalledOff)
                )
            );

        act.Should().Throw<ArgumentException>().WithMessage("*7 is not a member of Size*");
    }

    [Test]
    public void A_costly_answer_first_taken_by_an_outcome_for_several_answers_is_refused()
    {
        var act = () =>
            Built(m =>
                m.Decides<Verdict>(
                    R.Reviewing,
                    d =>
                        d.About((Order o) => o.Text)
                            .Costly(Verdict.Keep)
                            .On([Verdict.Keep, Verdict.Drop], R.Kept)
                            .Unsure(R.Unsure)
                            .Failed(R.Stuck)
                            .Cancelled(R.CalledOff)
                )
            );

        act.Should()
            .Throw<ArgumentException>()
            .WithMessage(
                "*On([Verdict.Keep, Verdict.Drop], ...) takes Keep*costly*decider's answer alone*"
            );
    }

    [Test]
    public void An_outcome_for_several_answers_is_a_costly_answers_fallback()
    {
        var b = Built(m =>
            m.Decides<Verdict>(
                R.Reviewing,
                d =>
                    d.About((Order o) => o.Text)
                        .Costly(Verdict.Keep)
                        .On(Verdict.Keep, R.Kept, when: Rules.Field((Order o) => o.Known).IsTrue())
                        .On([Verdict.Keep, Verdict.Drop], R.Dropped)
                        .Unsure(R.Unsure)
                        .Failed(R.Stuck)
                        .Cancelled(R.CalledOff)
            )
        );

        Answered(b, "Keep", new JsonObject { ["text"] = "x", ["known"] = true })
            .Should()
            .Be(nameof(R.Kept));
        Answered(b, "Keep", new JsonObject { ["text"] = "x", ["known"] = false })
            .Should()
            .Be(nameof(R.Dropped));
        Answered(b, "Drop").Should().Be(nameof(R.Dropped));
    }
}

using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Decisions;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Core.Junction;
using Trax.Core.Monad;
using Trax.Core.Train;

namespace Trax.Core.Tests.Unit.UnitTests.Decisions;

/// <summary>
/// The deciders Trax ships, the key a question is asked under, the order an enum's levels are
/// offered in, and questions whose options are data rather than an enum.
/// </summary>
public class DeciderTests : TestSetup
{
    private static DecisionRequest Request(params Question[] questions) =>
        new("Train", "state", questions);

    private static readonly ChoiceQuestion LaneQuestion = new(
        QuestionKey.For<Lane>(),
        "Which lane?",
        [new Criterion("Left", Description: null), new Criterion("Right", Description: null)]
    );

    private static readonly YesNoQuestion FlagQuestion = new(
        QuestionKey.For<Flag>(),
        "Is the flag up?",
        Yes: null,
        No: null
    );

    #region CascadingDecider

    [Test]
    public async Task Cascade_WhenTheFirstDeciderFails_AsksTheSecondEverything()
    {
        var then = new ScriptedDecider().Choose(Lane.Right).YesNo<Flag>(0.9);
        var cascade = new CascadingDecider(
            new ScriptedDecider().Throws(new HttpRequestException("model endpoint returned 503")),
            then
        );

        var result = await cascade.Decide(Request(LaneQuestion, FlagQuestion), default);

        result.Answers.Keys.Should().BeEquivalentTo(LaneQuestion.Key, FlagQuestion.Key);
        then.Requests.Should().ContainSingle().Which.Questions.Should().HaveCount(2);
    }

    [Test]
    public async Task Cascade_WhenTheCallerCancels_DoesNotFallThrough()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var then = new ScriptedDecider().Choose(Lane.Right);
        var cascade = new CascadingDecider(
            new ScriptedDecider().Throws(new OperationCanceledException(cts.Token)),
            then
        );

        var act = () => cascade.Decide(Request(LaneQuestion), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        then.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task Cascade_ANaNConfidence_IsEscalated()
    {
        var then = new ScriptedDecider().Choose(Lane.Right);
        var cascade = new CascadingDecider(
            new ScriptedDecider().Choose(Lane.Left, confidence: double.NaN),
            then
        );

        var result = await cascade.Decide(Request(LaneQuestion), default);

        result.Answers[LaneQuestion.Key].Should().Be(new ChoiceAnswer("Right"));
    }

    [Test]
    public async Task Cascade_ANaNProbability_IsEscalated()
    {
        var then = new ScriptedDecider().YesNo<Flag>(0.05);
        var cascade = new CascadingDecider(new ScriptedDecider().YesNo<Flag>(double.NaN), then);

        var result = await cascade.Decide(Request(FlagQuestion), default);

        result.Answers[FlagQuestion.Key].Should().Be(new YesNoAnswer(0.05));
    }

    [TestCaseSource(nameof(UnfitFirstAnswers))]
    public async Task Cascade_AnAnswerThatDoesNotFitTheQuestion_IsEscalated(
        Question question,
        Answer unfit
    )
    {
        var then = new ScriptedDecider().Choose(Lane.Right).YesNo<Flag>(0.05).Score<Temperature>(1);
        var cascade = new CascadingDecider(
            new ScriptedDecider().Answer(question.Key, _ => unfit),
            then
        );

        var result = await cascade.Decide(Request(question), default);

        then.Requests.Should().ContainSingle("an answer the run would refuse is not a sure one");
        result.Answers[question.Key].Should().NotBe(unfit);
    }

    private static readonly ScoreQuestion WarmthQuestion = new(
        QuestionKey.For<Temperature>(),
        "How warm?",
        [
            new Criterion("Freezing", Description: null),
            new Criterion("Cold", Description: null),
            new Criterion("Mild", Description: null),
            new Criterion("Hot", Description: null),
        ]
    );

    private static IEnumerable<TestCaseData> UnfitFirstAnswers()
    {
        TestCaseData Case(string name, Question question, Answer answer) =>
            new TestCaseData(question, answer).SetName($"Cascade_Escalates_{name}");

        yield return Case("AnOptionItWasNotOffered", LaneQuestion, new ChoiceAnswer("Banana"));
        yield return Case("AConfidenceAboveOne", LaneQuestion, new ChoiceAnswer("Left", 1.5));
        yield return Case(
            "AProbabilityOutsideZeroToOne",
            LaneQuestion,
            new ChoiceAnswer(
                "Left",
                1,
                new Dictionary<string, double>(StringComparer.Ordinal) { ["Left"] = 2 }
            )
        );
        yield return Case("AnotherKindOfAnswer", LaneQuestion, new YesNoAnswer(0.99));
        yield return Case("AYesNoAboveOne", FlagQuestion, new YesNoAnswer(1.5));
        yield return Case("AScoreOffTheLevels", WarmthQuestion, new ScoreAnswer(4));
        yield return Case(
            "TooFewLevelProbabilities",
            WarmthQuestion,
            new ScoreAnswer(1, 1, [0.1, 0.9])
        );
    }

    [TestCase(1.5, 0.2, 0.8, "escalateBelow")]
    [TestCase(double.NaN, 0.2, 0.8, "escalateBelow")]
    [TestCase(0.8, -0.1, 0.8, "unsureAbove")]
    [TestCase(0.8, 0.2, 1.1, "unsureBelow")]
    [TestCase(0.8, 0.9, 0.1, "unsureBelow")]
    public void Cascade_ABandThatIsNotAProbabilityOrRunsBackwards_IsRefused(
        double escalateBelow,
        double unsureAbove,
        double unsureBelow,
        string parameter
    )
    {
        var act = () =>
            new CascadingDecider(
                new ScriptedDecider(),
                new ScriptedDecider(),
                escalateBelow,
                unsureAbove,
                unsureBelow
            );

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be(parameter);
    }

    #endregion

    #region ScriptedDecider

    [Test]
    public async Task Scripted_AskedFromManyThreadsAtOnce_KeepsEveryRequest()
    {
        var decider = new ScriptedDecider().Choose(Lane.Left);
        const int asked = 2000;

        await Task.WhenAll(
            Enumerable
                .Range(0, asked)
                .Select(_ => Task.Run(() => decider.Decide(Request(LaneQuestion), default)))
        );

        decider.Requests.Should().HaveCount(asked);
    }

    #endregion

    #region Question keys

    [Test]
    public void QuestionKey_TellsApartNestedTypesThatShareAName()
    {
        QuestionKey.For<Billing.Priority>().Should().NotBe(QuestionKey.For<Support.Priority>());
        QuestionKey.For<Wrapper<Flag>>().Should().NotBe(QuestionKey.For<Wrapper<Lane>>());
    }

    [Test]
    public async Task QuestionKey_TwoQuestionsWithTheSameShortName_AreAskedTogether()
    {
        var decider = new ScriptedDecider()
            .Choose(Billing.Priority.High)
            .Choose(Support.Priority.Urgent);

        var result = await new PriorityTrain(decider).RunEither("x");

        result.IsRight.Should().BeTrue();
        decider.Requests.Should().ContainSingle().Which.Questions.Should().HaveCount(2);
    }

    [Test]
    public async Task QuestionKey_RuleDeciderKeepsARulePerKey()
    {
        var rules = new RuleDecider()
            .YesNo<string, Wrapper<Flag>>(_ => true)
            .YesNo<string, Wrapper<Lane>>(_ => false);

        var result = await rules.Decide(
            Request(
                new YesNoQuestion(QuestionKey.For<Wrapper<Flag>>(), "?", Yes: null, No: null),
                new YesNoQuestion(QuestionKey.For<Wrapper<Lane>>(), "?", Yes: null, No: null)
            ),
            default
        );

        result.Answers.Values.Should().Equal(new YesNoAnswer(1.0), new YesNoAnswer(0.0));
    }

    #endregion

    #region Enum order

    [Test]
    public void EnumMembers_OrdersNegativeMembersFirst() =>
        EnumMembers<Temperature>
            .Ordered.Should()
            .Equal(Temperature.Freezing, Temperature.Cold, Temperature.Mild, Temperature.Hot);

    [Test]
    public void EnumMembers_OrdersAnUnsignedEnumAboveTheSignedRange() =>
        EnumMembers<Huge>.Ordered.Should().Equal(Huge.Small, Huge.Large);

    [Test]
    public async Task Scale_OnAnEnumWithNegativeMembers_OffersTheLevelsLowestFirstAndRoutesByThem()
    {
        var decider = new ScriptedDecider().Score<Temperature>(1);

        var result = await new ThermostatTrain(decider).RunEither("x");

        result.IsRight.Should().BeTrue();
        decider
            .Requests.Single()
            .Questions.Single()
            .Should()
            .BeOfType<ScoreQuestion>()
            .Which.Levels.Select(l => l.Name)
            .Should()
            .Equal("Freezing", "Cold", "Mild", "Hot");
        ThermostatTrain
            .Taken.Should()
            .Be("Freezing", "score 1 is Cold, and Freezing's track covers it");
    }

    [Test]
    public async Task RuleDecider_ScoresANegativeMemberByItsPlaceOnTheScale()
    {
        var rules = new RuleDecider().Score<string, Temperature>(_ => Temperature.Cold);

        var result = await rules.Decide(
            Request(new ScoreQuestion(QuestionKey.For<Temperature>(), "?", [])),
            default
        );

        result.Answers.Values.Single().Should().Be(new ScoreAnswer(1));
    }

    #endregion

    #region Questions whose options are data

    private static DataQuestion TicketRoute(string? decidedBy = null) =>
        new(
            DataQuestionKind.Choice,
            "ticket-route",
            "Which team should handle this support ticket?",
            [
                new DataOption(
                    "Refund",
                    "The customer wants their money back for an order.",
                    RequireConfidence: 0.7
                ),
                new DataOption("Escalate", "An outage, a security problem or a legal threat."),
                new DataOption("SelfServe", "A how-to question the help centre already answers."),
            ]
        )
        {
            DecidedBy = decidedBy,
        };

    private static ScriptedDecider Routes(string choice, double confidence) =>
        new ScriptedDecider().Answer("ticket-route", _ => new ChoiceAnswer(choice, confidence));

    [Test]
    public async Task Data_AChoiceWithABar_TakesWhatClearsItMarksWhatFallsBelowAndRefusesAnUnknownOption()
    {
        var observer = new DataObserver();
        var question = TicketRoute();

        var sure = await new DataTrain(
            q => q.Ask(question),
            Routes("Refund", 0.8),
            observer
        ).RunEither("my order arrived broken, I want my money back");
        var unsure = await new DataTrain(
            q => q.Ask(question),
            Routes("Refund", 0.6),
            observer
        ).RunEither("not sure this is right");
        var unfit = await new DataTrain(
            q => q.Ask(question),
            Routes("Banana", 0.9),
            observer
        ).RunEither("x");

        sure.Unwrap()
            .Should()
            .Be(
                new DataDecision(
                    "ticket-route",
                    "Refund",
                    0.8,
                    Unsure: false,
                    Probabilities: null,
                    Model: null
                )
            );
        unsure.Unwrap().Should().Match<DataDecision>(d => d.Choice == "Refund" && d.Unsure);

        var failure = unfit.Swap().ValueUnsafe();
        failure.Message.Should().Contain("'Banana', which is not one of its options");
        ((TrainExceptionData)failure.Data["TrainExceptionData"].NotNull())
            .FailureClass.Should()
            .Be(FailureClass.Transient, "a model asked again may well answer properly");

        observer
            .Made.Select(m => m.Answer)
            .Should()
            .Equal(new ChoiceAnswer("Refund", 0.8), new ChoiceAnswer("Refund", 0.6));
        observer.Made.Should().AllSatisfy(m => m.QuestionType.Should().Be(typeof(DataDecision)));
        observer
            .Refused.Should()
            .ContainSingle()
            .Which.Reason.Should()
            .Contain("'Banana', which is not one of its options");
    }

    [Test]
    public async Task Data_TheDeciderIsAskedTheQuestionATypedChoiceWouldAsk()
    {
        var decider = Routes("Escalate", 1);

        await new DataTrain(q => q.Ask(TicketRoute()), decider, new DataObserver()).RunEither("x");

        decider
            .Requests.Single()
            .Questions.Single()
            .Should()
            .BeEquivalentTo(
                new ChoiceQuestion(
                    "ticket-route",
                    "Which team should handle this support ticket?",
                    [
                        new Criterion(
                            "Refund",
                            "The customer wants their money back for an order."
                        ),
                        new Criterion(
                            "Escalate",
                            "An outage, a security problem or a legal threat."
                        ),
                        new Criterion(
                            "SelfServe",
                            "A how-to question the help centre already answers."
                        ),
                    ]
                )
            );
    }

    [Test]
    public async Task Data_BuiltFromTheStateWhenItRuns_IsAskedOfTheDeciderItsKeyNames()
    {
        var triage = Routes("SelfServe", 0.9);
        var services = new ServiceCollection();
        services.AddSingleton<IDecider>(
            new ScriptedDecider().Throws(
                new InvalidOperationException("the unkeyed decider was asked")
            )
        );
        services.AddKeyedSingleton<IDecider>("triage", triage);
        await using var provider = services.BuildServiceProvider();

        var result = await new DataTrain(
            q =>
                q.Ask(state =>
                    string.Equals(state, "ticket", StringComparison.Ordinal)
                        ? TicketRoute("triage")
                        : TicketRoute()
                ),
            provider,
            new DataObserver()
        ).RunEither("ticket");

        result.Unwrap().Choice.Should().Be("SelfServe");
        triage.Requests.Should().ContainSingle().Which.State.Should().Be("ticket");
    }

    [Test]
    public async Task Data_ADeciderKeyNothingIsRegisteredUnder_IsRefusedPermanently()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDecider>(Routes("Refund", 1));
        await using var provider = services.BuildServiceProvider();

        var result = await new DataTrain(
            q => q.Ask(_ => TicketRoute("nobody")),
            provider,
            new DataObserver()
        ).RunEither("x");

        var failure = result.Swap().ValueUnsafe();
        failure.Message.Should().Contain("needs a decider registered under the key 'nobody'");
        ((TrainExceptionData)failure.Data["TrainExceptionData"].NotNull())
            .FailureClass.Should()
            .Be(FailureClass.Permanent);
    }

    [TestCase(0.2, "No", 0.8, false)]
    [TestCase(0.85, "Yes", 0.85, true)]
    [TestCase(0.95, "Yes", 0.95, false)]
    public async Task Data_AYesNo_TakesTheSideTheProbabilityFallsOnAndItsBar(
        double probability,
        string side,
        double confidence,
        bool unsure
    )
    {
        var question = new DataQuestion(
            DataQuestionKind.YesNo,
            "urgent",
            "Does the ticket need an answer today?",
            [new DataOption("Yes", "It does.", RequireConfidence: 0.9)]
        );
        var decider = new ScriptedDecider().Answer("urgent", _ => new YesNoAnswer(probability));

        var result = await new DataTrain(
            q => q.Ask(question),
            decider,
            new DataObserver()
        ).RunEither("x");

        result
            .Unwrap()
            .Should()
            .Match<DataDecision>(d =>
                d.Choice == side && Math.Abs(d.Confidence - confidence) < 1e-9 && d.Unsure == unsure
            );
        decider
            .Requests.Single()
            .Questions.Single()
            .Should()
            .Be(
                new YesNoQuestion(
                    "urgent",
                    "Does the ticket need an answer today?",
                    "It does.",
                    No: null
                )
            );
    }

    [Test]
    public async Task Data_AScore_RoundsToItsNearestLevelAndKeepsThePosition()
    {
        var question = new DataQuestion(
            DataQuestionKind.Score,
            "severity",
            "How severe is the outage?",
            [new DataOption("Low"), new DataOption("Medium"), new DataOption("High")]
        )
        {
            RequireConfidence = 0.5,
        };
        var decider = new ScriptedDecider().Answer("severity", _ => new ScoreAnswer(1.6, 0.4));

        var result = await new DataTrain(
            q => q.Ask(question),
            decider,
            new DataObserver()
        ).RunEither("x");

        result
            .Unwrap()
            .Should()
            .Match<DataDecision>(d =>
                d.Choice == "High" && d.Score == 1.6 && d.Confidence == 0.4 && d.Unsure
            );
    }

    [Test]
    public async Task Data_ARecordedAnswer_IsReplayedInsteadOfAskingAgain()
    {
        var journal = new DataJournal();
        var question = TicketRoute();

        (
            await new DataTrain(q => q.Ask(question), Routes("Refund", 0.8), journal).RunEither(
                "same state"
            )
        )
            .IsRight.Should()
            .BeTrue();

        var again = Routes("Escalate", 1);
        var replayed = await new DataTrain(q => q.Ask(question), again, journal).RunEither(
            "same state"
        );

        replayed.Unwrap().Choice.Should().Be("Refund");
        again.Requests.Should().BeEmpty();
        journal.Made[^1].Replayed.Should().BeTrue();
    }

    [TestCaseSource(nameof(UnworkableDataQuestions))]
    public void Data_ADeclarationThatCannotWork_SaysWhy(DataQuestion question, string reason) =>
        question.Problems().Should().Contain(p => p.Contains(reason));

    private static TestCaseData DataCase(string name, DataQuestion question, string reason) =>
        new TestCaseData(question, reason).SetName($"Data_Refuses_{name}");

    private static DataQuestion DataChoice(params DataOption[] options) =>
        new(DataQuestionKind.Choice, "route", "Which way?", options);

    private static IEnumerable<TestCaseData> UnworkableDataQuestions() =>
        UnworkableDataDeclarations().Concat(UnworkableDataOptions());

    private static IEnumerable<TestCaseData> UnworkableDataDeclarations()
    {
        yield return DataCase(
            "AKeyThatCannotBeSent",
            DataChoice(new DataOption("A")) with
            {
                Key = "a key",
            },
            "asks under the question key 'a key'"
        );
        yield return DataCase(
            "NoWords",
            DataChoice(new DataOption("A")) with
            {
                Asking = " ",
            },
            "asks nothing under the question key 'route'"
        );
        yield return DataCase(
            "AKindTraxDoesNotAsk",
            DataChoice(new DataOption("A")) with
            {
                Kind = (DataQuestionKind)9,
            },
            "not a kind Trax asks"
        );
    }

    private static IEnumerable<TestCaseData> UnworkableDataOptions()
    {
        yield return DataCase("NoOptions", DataChoice(), "offers no options");
        yield return DataCase(
            "AnOptionTwice",
            DataChoice(new DataOption("A"), new DataOption("A")),
            "offers the option 'A' twice"
        );
        yield return DataCase(
            "AnOptionNameThatCannotBeSent",
            DataChoice(new DataOption("A B")),
            "offers an option named 'A B'"
        );
        yield return DataCase(
            "ABarAboveOne",
            DataChoice(new DataOption("A", RequireConfidence: 1.5)),
            "requires a confidence of 1.5 for 'A'"
        );
        yield return DataCase(
            "AQuestionBarThatIsNotANumber",
            DataChoice(new DataOption("A")) with
            {
                RequireConfidence = double.NaN,
            },
            "requires a confidence of NaN for 'route'"
        );
        yield return DataCase(
            "ADeciderKeyThatCannotBeSent",
            DataChoice(new DataOption("A")) with
            {
                DecidedBy = "",
            },
            "names the decider key ''"
        );
        yield return DataCase(
            "AScoreOnOneLevel",
            new DataQuestion(DataQuestionKind.Score, "s", "How much?", [new DataOption("Only")]),
            "fewer than two levels"
        );
        yield return DataCase(
            "AYesNoWithAThirdSide",
            new DataQuestion(DataQuestionKind.YesNo, "y", "Is it?", [new DataOption("Maybe")]),
            "whose options can only be Yes and No"
        );
    }

    [Test]
    public void Data_AWorkableDeclaration_HasNoProblems() =>
        TicketRoute("triage").Problems().Should().BeEmpty();

    [Test]
    public void Data_ADeclarationThatCannotWork_IsRefusedWhenTheChainIsRead() =>
        ChainVerification
            .Verify(
                new DataTrain(
                    q => q.Ask(TicketRoute() with { Options = [] }),
                    new ScriptedDecider(),
                    new DataObserver()
                ).DeclaredChain(),
                typeof(string),
                typeof(DataDecision)
            )
            .Should()
            .Contain(f =>
                f.IsRefusal && f.Reason.Contains("offers no options under 'ticket-route'")
            );

    [Test]
    public async Task Data_BuiltWhenItRunsWithProblems_IsRefusedPermanentlyBeforeTheDeciderIsAsked()
    {
        var decider = Routes("Refund", 1);

        var result = await new DataTrain(
            q => q.Ask(_ => TicketRoute() with { Key = "not a key" }),
            decider,
            new DataObserver()
        ).RunEither("x");

        var failure = result.Swap().ValueUnsafe();
        failure.Message.Should().Contain("asks under the question key 'not a key'");
        ((TrainExceptionData)failure.Data["TrainExceptionData"].NotNull())
            .FailureClass.Should()
            .Be(FailureClass.Permanent);
        decider.Requests.Should().BeEmpty();
    }

    [Test]
    public void Data_BuiltWhenItRuns_IsReadAsADecideThatPutsADataDecisionInMemory() =>
        ChainVerification
            .Verify(
                new DataTrain(
                    q => q.Ask(_ => TicketRoute()),
                    new ScriptedDecider(),
                    new DataObserver()
                ).DeclaredChain(),
                typeof(string),
                typeof(DataDecision)
            )
            .Should()
            .BeEmpty();

    [TestCase(true)]
    [TestCase(false)]
    public void Data_AskedAlongsideAnotherQuestion_IsRefused(bool builtWhenRun) =>
        ChainVerification
            .Verify(
                new DataTrain(
                    q =>
                        builtWhenRun
                            ? q.Choice<Lane>().Ask(_ => TicketRoute())
                            : q.Choice<Lane>().Ask(TicketRoute()),
                    new ScriptedDecider(),
                    new DataObserver()
                ).DeclaredChain(),
                typeof(string),
                typeof(DataDecision)
            )
            .Should()
            .Contain(f => f.IsRefusal && f.Reason.Contains("alongside other questions"));

    #endregion

    #region Fixtures

    /// <summary>Two enums with one name, nested in different types.</summary>
    public static class Billing
    {
        [Asks("How soon must billing act?")]
        public enum Priority
        {
            Low,
            High,
        }
    }

    public static class Support
    {
        [Asks("How soon must support act?")]
        public enum Priority
        {
            Normal,
            Urgent,
        }
    }

    [Asks("Which lane?")]
    public enum Lane
    {
        Left,
        Right,
    }

    [Asks("Is the flag up?")]
    public sealed class Flag;

    [Asks("Is it wrapped?")]
    public sealed class Wrapper<T>;

    [Asks("How warm?")]
    public enum Temperature
    {
        Mild = 0,
        Hot = 1,
        Freezing = -2,
        Cold = -1,
    }

    [Asks("How big?")]
    public enum Huge : ulong
    {
        Large = ulong.MaxValue,
        Small = 1,
    }

    private sealed class DataTrain : Train<string, DataDecision>
    {
        private readonly Func<Questions<string>, Questions<string>> _questions;
        private readonly IServiceProvider? _services;
        private readonly IDecider? _decider;
        private readonly IDecisionObserver _observer;

        public DataTrain(
            Func<Questions<string>, Questions<string>> questions,
            IDecider decider,
            IDecisionObserver observer
        )
        {
            _questions = questions;
            _decider = decider;
            _observer = observer;
        }

        public DataTrain(
            Func<Questions<string>, Questions<string>> questions,
            IServiceProvider services,
            IDecisionObserver observer
        )
        {
            _questions = questions;
            _services = services;
            _observer = observer;
        }

        protected override Task<Either<Exception, DataDecision>> Junctions()
        {
            var monad = _services is not null
                ? AddServices<IServiceProvider, IDecisionObserver>(_services, _observer)
                : AddServices<IDecider, IDecisionObserver>(_decider.NotNull(), _observer);

            if (_observer is IDecisionReplay replay)
                monad = monad.AddServices(replay);

            return monad.Decide<string>(_questions).Resolve();
        }
    }

    private class DataObserver : IDecisionObserver
    {
        public List<DecisionMade> Made { get; } = [];

        public List<DecisionRefused> Refused { get; } = [];

        public Task Decided(DecisionMade decision, CancellationToken cancellationToken)
        {
            Made.Add(decision);
            return Task.CompletedTask;
        }

        public Task Routed(TrackRouted routing, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        Task IDecisionObserver.Refused(DecisionRefused refusal, CancellationToken cancellationToken)
        {
            Refused.Add(refusal);
            return Task.CompletedTask;
        }
    }

    /// <summary>Records each answer with its fingerprint and state hash, and replays it by key.</summary>
    private sealed class DataJournal : DataObserver, IDecisionReplay
    {
        public Task<RecordedAnswer?> Replay(
            string train,
            string runId,
            string key,
            int occurrence,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                Made.LastOrDefault(m =>
                    string.Equals(m.Question.Key, key, StringComparison.Ordinal)
                )
                    is { } made
                    ? new RecordedAnswer(made.Answer, made.Fingerprint)
                    {
                        StateHash = made.StateHash,
                    }
                    : null
            );
    }

    private sealed class PriorityTrain(IDecider decider) : Train<string, bool>
    {
        protected override Task<Either<Exception, bool>> Junctions() =>
            AddServices(decider)
                .Decide<string>(q => q.Choice<Billing.Priority>().Choice<Support.Priority>())
                .Chain<StringToBool>()
                .Resolve();
    }

    private sealed class ThermostatTrain(IDecider decider) : Train<string, bool>
    {
        public static string? Taken { get; private set; }

        protected override Task<Either<Exception, bool>> Junctions() =>
            AddServices(decider)
                .Scale<string, Temperature>(s =>
                    s.AtLeast(Temperature.Freezing, f => f.Chain(new Note("Freezing")))
                        .AtLeast(Temperature.Mild, m => m.Chain(new Note("Mild")))
                )
                .Chain<StringToBool>()
                .Resolve();

        private sealed class Note(string track) : Junction<string, string>
        {
            public override Task<string> Run(string input)
            {
                Taken = track;
                return Task.FromResult(input);
            }
        }
    }

    private sealed class StringToBool : Junction<string, bool>
    {
        public override Task<bool> Run(string input) => Task.FromResult(true);
    }

    #endregion
}

using AwesomeAssertions;
using Trax.Core.Decisions;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Core.Junction;
using Trax.Core.Monad;
using Trax.Core.Train;
using Before = Trax.Core.Tests.Unit.UnitTests.Decisions.Keys.Before;
using Elsewhere = Trax.Core.Tests.Unit.UnitTests.Decisions.Keys.Elsewhere;
using Renamed = Trax.Core.Tests.Unit.UnitTests.Decisions.Keys.Renamed;

namespace Trax.Core.Tests.Unit.UnitTests.Decisions
{
    /// <summary>
    /// The key a question is asked under is short and leaves the namespace out, so a move to
    /// another namespace neither shifts what a model is told nor stops a requeue replaying.
    /// [Asks(Key = ...)] sets one explicitly, and two types one train would ask under one key are
    /// refused rather than having their answers mixed up.
    /// </summary>
    public class QuestionKeyTests : TestSetup
    {
        #region The default key

        [Test]
        public void For_ATopLevelType_IsItsNameWithoutTheNamespace() =>
            QuestionKey.For<Before.RefundChoice>().Should().Be("RefundChoice");

        [Test]
        public void For_ANestedType_IsPrefixedWithTheTypesItIsNestedIn() =>
            QuestionKey.For<Queue.Lane>().Should().Be("QuestionKeyTests.Queue.Lane");

        [Test]
        public void For_AGenericType_WritesItsArgumentsReadably() =>
            QuestionKey
                .For<Flag<Before.RefundChoice, Queue.Lane>>()
                .Should()
                .Be("QuestionKeyTests.Flag<RefundChoice,QuestionKeyTests.Queue.Lane>");

        [Test]
        public void For_ATypeMovedToAnotherNamespace_KeepsItsKey() =>
            QuestionKey
                .For<Renamed.RefundChoice>()
                .Should()
                .Be(QuestionKey.For<Before.RefundChoice>());

        #endregion

        #region The explicit key

        [Test]
        public void For_ATypeThatSetsAKey_IsThatKey() =>
            QuestionKey.For<Keyed>().Should().Be("refund_choice");

        [Test]
        public void For_AGenericArgumentThatSetsAKey_IsWrittenByThatKey() =>
            QuestionKey
                .For<Flag<Keyed, Queue.Lane>>()
                .Should()
                .Be("QuestionKeyTests.Flag<refund_choice,QuestionKeyTests.Queue.Lane>");

        [TestCase("refund_choice", true)]
        [TestCase("Refunds.v2-choice", true)]
        [TestCase("", false)]
        [TestCase("refund choice", false)]
        [TestCase("refund\"choice", false)]
        [TestCase("rückerstattung", false)]
        public void IsValid_TakesOnlyAShortAsciiKey(string key, bool valid) =>
            QuestionKey.IsValid(key).Should().Be(valid);

        [Test]
        public void IsValid_RefusesAKeyLongerThanTheMaximum()
        {
            QuestionKey.IsValid(new string('k', QuestionKey.MaxLength)).Should().BeTrue();
            QuestionKey.IsValid(new string('k', QuestionKey.MaxLength + 1)).Should().BeFalse();
        }

        [Test]
        public async Task Run_TheDeciderIsAskedUnderTheExplicitKey()
        {
            var decider = new ScriptedDecider().Choose(Keyed.Full);

            var result = await new KeyTrain(
                t => t.Decide<string>(q => q.Choice<Keyed>()),
                decider
            ).RunEither("x");

            result.IsRight.Should().BeTrue();
            decider.Requests.Single().Questions.Single().Key.Should().Be("refund_choice");
        }

        [Test]
        public void Verify_AnExplicitKeyThatIsNotValid_IsRefused() =>
            Verify(t => t.Decide<string>(q => q.Choice<BadlyKeyed>()))
                .Should()
                .Contain(f =>
                    f.IsRefusal
                    && f.Reason.Contains("declares the question key 'refund choice'")
                    && f.Reason.Contains($"1 to {QuestionKey.MaxLength} ASCII letters")
                );

        #endregion

        #region Two types under one key

        [Test]
        public void Verify_TwoTypesWithOneKeyInOneDecide_IsRefused() =>
            Verify(t =>
                    t.Decide<string>(q =>
                        q.Choice<Before.RefundChoice>().Choice<Elsewhere.RefundChoice>()
                    )
                )
                .Should()
                .Contain(f =>
                    f.IsRefusal
                    && f.Reason.Contains("under the same question key 'RefundChoice'")
                    && f.Reason.Contains("Key = ")
                );

        [Test]
        public void Verify_TwoTypesWithOneKeyInDifferentSteps_IsRefused() =>
            Verify(t =>
                    t.Decide<string>(q => q.Choice<Before.RefundChoice>())
                        .Decide<string>(q => q.Choice<Elsewhere.RefundChoice>())
                )
                .Should()
                .ContainSingle(f => f.IsRefusal)
                .Which.Reason.Should()
                .Contain("under the same question key 'RefundChoice'");

        [Test]
        public void Verify_TwoTypesWithOneKey_OneInsideATrack_IsRefused() =>
            Verify(t =>
                    t.Decide<string>(q => q.Choice<Before.RefundChoice>())
                        .Switch<string, Queue.Lane>(s =>
                            s.When(
                                    Queue.Lane.Left,
                                    l => l.Decide<string>(q => q.Choice<Elsewhere.RefundChoice>())
                                )
                                .When(Queue.Lane.Right, r => r)
                        )
                )
                .Should()
                .Contain(f =>
                    f.IsRefusal && f.Reason.Contains("under the same question key 'RefundChoice'")
                );

        [Test]
        public void Verify_OneTypeAskedInTwoSteps_IsNotACollision() =>
            Verify(t =>
                    t.Decide<string>(q => q.Choice<Before.RefundChoice>())
                        .Decide<string>(q => q.Choice<Before.RefundChoice>())
                )
                .Should()
                .NotContain(f => f.IsRefusal);

        [Test]
        public void Verify_TwoTypesWithOneName_OneSettingAKeyOfItsOwn_IsNotACollision() =>
            Verify(t =>
                    t.Decide<string>(q =>
                        q.Choice<Before.RefundChoice>().Choice<Elsewhere.Keyed.RefundChoice>()
                    )
                )
                .Should()
                .NotContain(f => f.IsRefusal);

        [Test]
        public async Task Run_TwoTypesWithOneKeyInDifferentSteps_IsRefusedPermanentlyBeforeTheSecondIsAsked()
        {
            var decider = new ScriptedDecider()
                .Choose(Before.RefundChoice.Full)
                .Choose(Elsewhere.RefundChoice.Credit);

            var result = await new KeyTrain(
                t =>
                    t.Decide<string>(q => q.Choice<Before.RefundChoice>())
                        .Decide<string>(q => q.Choice<Elsewhere.RefundChoice>()),
                decider
            ).RunEither("x");

            var failure = result.Swap().ValueUnsafe();
            failure.Message.Should().Contain("under the same question key 'RefundChoice'");
            ((TrainExceptionData)failure.Data["TrainExceptionData"].NotNull())
                .FailureClass.Should()
                .Be(FailureClass.Permanent);
            decider.Requests.Should().ContainSingle("the second question is never asked");
        }

        #endregion

        #region The fingerprint

        [Test]
        public async Task Fingerprint_IsTheSameWhenTheTypesMoveToAnotherNamespace()
        {
            var before = new Observer();
            var after = new Observer();

            await new KeyTrain(
                t => t.Decide<string>(q => q.Choice<Before.RefundChoice>()),
                new ScriptedDecider().Choose(Before.RefundChoice.Full),
                before
            ).RunEither("x");
            await new KeyTrain(
                t => t.Decide<string>(q => q.Choice<Renamed.RefundChoice>()),
                new ScriptedDecider().Choose(Renamed.RefundChoice.Full),
                after
            ).RunEither("x");

            after.Made.Single().Question.Key.Should().Be(before.Made.Single().Question.Key);
            after.Made.Single().Fingerprint.Should().Be(before.Made.Single().Fingerprint);
        }

        /// <summary>
        /// Hosts store this value with every recorded answer and replay only into an asking with
        /// the same one, so a typed question's key and fingerprint may never change, not even in
        /// how they are written down.
        /// </summary>
        [Test]
        public async Task Fingerprint_OfATypedQuestion_IsWhatEveryEarlierVersionRecorded()
        {
            var observer = new Observer();

            await new KeyTrain(
                t => t.Decide<string>(q => q.Choice<TicketTeam>()),
                new ScriptedDecider().Choose(TicketTeam.Refund),
                observer
            ).RunEither("x");

            observer.Made.Single().Question.Key.Should().Be("ticket-route");
            observer
                .Made.Single()
                .Fingerprint.Should()
                .Be("c90b5275145ab45a502ec73c91d7ad313d2f62a4e7de4dc9ed5fcc0c37db1e15");
        }

        [Test]
        public async Task Fingerprint_OfADataQuestion_IsTheTypedOnesAndIsKnownWithoutARun()
        {
            var typed = new Observer();
            var data = new Observer();
            var question = new DataQuestion(
                DataQuestionKind.Choice,
                "ticket-route",
                "Which team should handle this ticket?",
                [
                    new DataOption("Refund", "The customer wants their money back.", 0.7),
                    new DataOption("Escalate"),
                    new DataOption("SelfServe", "A how-to question the help centre answers."),
                ]
            )
            {
                RequireConfidence = 0.5,
            };

            await new KeyTrain(
                t => t.Decide<string>(q => q.Choice<TicketTeam>()),
                new ScriptedDecider().Choose(TicketTeam.Refund),
                typed
            ).RunEither("x");
            await new KeyTrain(
                t => t.Decide<string>(q => q.Ask(_ => question)),
                new ScriptedDecider().Answer("ticket-route", _ => new ChoiceAnswer("Refund")),
                data
            ).RunEither("x");

            data.Made.Single().Fingerprint.Should().Be(typed.Made.Single().Fingerprint);
            question
                .Fingerprint(typeof(string))
                .Should()
                .Be(typed.Made.Single().Fingerprint, "a tool computes what the host records");
            question
                .Fingerprint(typeof(int))
                .Should()
                .NotBe(typed.Made.Single().Fingerprint, "the state's type is part of the asking");
        }

        #endregion

        #region Fixtures

        private static IReadOnlyList<ChainFault> Verify(
            Func<MonadTask<string, bool>, MonadTask<string, bool>> chain
        ) =>
            ChainVerification.Verify(
                new KeyTrain(chain, new ScriptedDecider()).DeclaredChain(),
                typeof(string),
                typeof(bool)
            );

        [Asks("How should the refund be paid?", Key = "refund_choice")]
        public enum Keyed
        {
            Full,
            Credit,
        }

        [Asks("How should the refund be paid?", Key = "refund choice")]
        public enum BadlyKeyed
        {
            Full,
            Credit,
        }

        public static class Queue
        {
            [Asks("Which lane?")]
            public enum Lane
            {
                Left,
                Right,
            }
        }

        [Asks("Is it flagged?")]
        public sealed class Flag<TFirst, TSecond>;

        [Asks("Which team should handle this ticket?", Key = "ticket-route")]
        public enum TicketTeam
        {
            [System.ComponentModel.Description("The customer wants their money back.")]
            Refund,
            Escalate,

            [System.ComponentModel.Description("A how-to question the help centre answers.")]
            SelfServe,
        }

        private sealed class Observer : IDecisionObserver
        {
            public List<DecisionMade> Made { get; } = [];

            public Task Decided(DecisionMade decision, CancellationToken cancellationToken)
            {
                Made.Add(decision);
                return Task.CompletedTask;
            }

            public Task Routed(TrackRouted routing, CancellationToken cancellationToken) =>
                Task.CompletedTask;
        }

        private sealed class KeyTrain(
            Func<MonadTask<string, bool>, MonadTask<string, bool>> chain,
            IDecider decider,
            IDecisionObserver? observer = null
        ) : Train<string, bool>
        {
            protected override Task<Either<Exception, bool>> Junctions() =>
                chain(
                        AddServices<IDecider, IDecisionObserver>(
                                decider,
                                observer ?? new Observer()
                            )
                            .Chain<Start>()
                    )
                    .Chain<StringToBool>()
                    .Resolve();
        }

        private sealed class Start : Junction<string, string>
        {
            public override Task<string> Run(string input) => Task.FromResult(input);
        }

        private sealed class StringToBool : Junction<string, bool>
        {
            public override Task<bool> Run(string input) => Task.FromResult(true);
        }

        #endregion
    }
}

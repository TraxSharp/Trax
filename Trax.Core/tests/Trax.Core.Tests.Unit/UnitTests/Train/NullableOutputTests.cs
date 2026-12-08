using AwesomeAssertions;
using Trax.Core.Exceptions;
using Trax.Core.Functional;
using Trax.Core.Junction;
using Trax.Core.Train;

namespace Trax.Core.Tests.Unit.UnitTests.Train;

/// <summary>
/// A train or junction whose output is declared nullable may answer null; one whose output is
/// not keeps failing the run when it does.
/// </summary>
public class NullableOutputTests : TestSetup
{
    [Test]
    public async Task NullableOutput_AnsweringNull_Succeeds()
    {
        var either = await new MaybeTrain().RunEither("unknown");

        either.IsRight.Should().BeTrue();
        either.ValueUnsafe().Should().BeNull();
        (await new MaybeTrain().Run("unknown")).Should().BeNull();
    }

    [Test]
    public async Task NullableOutput_AnsweringAValue_ReturnsIt() =>
        (await new MaybeTrain().Run("known")).Should().Be("found");

    [Test]
    public async Task NullableValueTypeOutput_AnsweringNull_Succeeds() =>
        (await new MaybeCountTrain().Run("unknown")).Should().BeNull();

    [Test]
    public async Task NonNullOutput_AnsweringNull_Fails()
    {
        var either = await new StrictTrain().RunEither("unknown");

        either.IsLeft.Should().BeTrue();
        either
            .Swap()
            .ValueUnsafe()
            .Should()
            .BeOfType<TrainException>()
            .Which.Message.Should()
            .Contain(nameof(StrictJunction))
            .And.Contain("is not nullable");
    }

    [Test]
    public async Task NonNullTrain_WhoseJunctionAnswersNull_Fails()
    {
        var either = await new NarrowingTrain().RunEither("unknown");

        either.IsLeft.Should().BeTrue();
        either
            .Swap()
            .ValueUnsafe()
            .Message.Should()
            .Contain(nameof(NarrowingTrain))
            .And.Contain("is not nullable");
    }

    [Test]
    public async Task NullAnswer_ReplacesAnEarlierValueOfTheSameType() =>
        (await new ReplacedTrain().Run("unknown")).Should().BeNull();

    [Test]
    public async Task ATupleElement_AfterANullAnswer_IsTheAnswer() =>
        (await new NullThenTupleTrain().Run("id")).Should().Be(new Item("loaded"));

    [Test]
    public async Task AnExtractedValue_AfterANullAnswer_IsTheAnswer() =>
        (await new NullThenExtractTrain().Run("id")).Should().Be(new Item("boxed"));

    [Test]
    public async Task ANullAnswer_InAParallelBranch_IsTheTrainsAnswer()
    {
        var either = await new ParallelNullTrain().RunEither("id");

        either.IsRight.Should().BeTrue();
        either.ValueUnsafe().Should().BeNull();
    }

    [Test]
    public async Task ANullAnswer_InAParallelBranch_StillFailsANonNullTrain()
    {
        var either = await new ParallelNarrowingTrain().RunEither("id");

        either.IsLeft.Should().BeTrue();
        either
            .Swap()
            .ValueUnsafe()
            .Message.Should()
            .Contain(nameof(ParallelNarrowingTrain))
            .And.Contain("is not nullable");
    }

    [Test]
    public async Task AnEmptyEither_FromAHandWrittenJunction_FailsTheTrain()
    {
        var either = await new EmptyTrain().RunEither("id");

        either.IsLeft.Should().BeTrue();
        either
            .Swap()
            .ValueUnsafe()
            .Should()
            .BeOfType<TrainException>()
            .Which.Message.Should()
            .Contain(nameof(EmptyJunction))
            .And.Contain("empty Either");
    }

    [Test]
    public async Task AShortCircuitThatAnswersNull_IsSkipped() =>
        (await new ShortCircuitMissTrain().Run("id")).Should().Be(new Item("loaded"));

    [Test]
    public async Task AShortCircuitThatAnswersNull_IsSkippedByANonNullTrain() =>
        (await new StrictShortCircuitMissTrain().Run("id")).Should().Be(new Item("loaded"));

    [Test]
    public void Either_Right_StillRefusesNull() =>
        FluentActions
            .Invoking(() => Either<Exception, string?>.Right(value: null))
            .Should()
            .Throw<ArgumentNullException>();

    private sealed class MaybeJunction : Junction<string, string?>
    {
        public override Task<string?> Run(string input) =>
            Task.FromResult<string?>(
                string.Equals(input, "known", StringComparison.Ordinal) ? "found" : null
            );
    }

    private sealed class StrictJunction : Junction<string, string>
    {
        public override Task<string> Run(string input) => Task.FromResult(Null.Of<string>());
    }

    private sealed class MaybeCountJunction : Junction<string, int?>
    {
        public override Task<int?> Run(string input) =>
            Task.FromResult<int?>(
                string.Equals(input, "known", StringComparison.Ordinal) ? 1 : null
            );
    }

    private sealed class FoundJunction : Junction<string, string?>
    {
        public override Task<string?> Run(string input) => Task.FromResult<string?>("found");
    }

    private sealed record Item(string Name);

    private sealed record ItemBox(Item Item);

    private sealed class NoItem : Junction<string, Item?>
    {
        public override Task<Item?> Run(string input) => Task.FromResult<Item?>(null);
    }

    private sealed class LoadPair : Junction<string, (Item, int)>
    {
        public override Task<(Item, int)> Run(string input) =>
            Task.FromResult((new Item("loaded"), 1));
    }

    private sealed class LoadBox : Junction<string, ItemBox>
    {
        public override Task<ItemBox> Run(string input) =>
            Task.FromResult(new ItemBox(new Item("boxed")));
    }

    private sealed class NullThenTupleTrain : Train<string, Item?>
    {
        protected override Task<Either<Exception, Item?>> Junctions() =>
            Chain<NoItem>().Chain<LoadPair>().Resolve();
    }

    private sealed class NullThenExtractTrain : Train<string, Item?>
    {
        protected override Task<Either<Exception, Item?>> Junctions() =>
            Chain<NoItem>().Chain<LoadBox>().Extract<ItemBox, Item>().Resolve();
    }

    private sealed class CountInput : Junction<string, int>
    {
        public override Task<int> Run(string input) => Task.FromResult(input.Length);
    }

    private sealed class ParallelNullTrain : Train<string, Item?>
    {
        protected override Task<Either<Exception, Item?>> Junctions() =>
            Parallel(p =>
                    p.Branch("lookup", b => b.Chain<NoItem>())
                        .Branch("count", b => b.Chain<CountInput>())
                )
                .Resolve();
    }

    private sealed class ParallelNarrowingTrain : Train<string, Item>
    {
        protected override Task<Either<Exception, Item>> Junctions() =>
            Parallel(p =>
                    p.Branch("lookup", b => b.Chain<NoItem>())
                        .Branch("count", b => b.Chain<CountInput>())
                )
                .Resolve();
    }

    private sealed class EmptyJunction : IJunction<string, Item>
    {
        public Task<Item> Run(string input) => Task.FromResult(new Item("unused"));

        public Task<Either<Exception, Item>> RailwayJunction<TTrainIn, TTrainOut>(
            Either<Exception, string> previousOutput,
            Train<TTrainIn, TTrainOut> train
        ) => Task.FromResult(default(Either<Exception, Item>));
    }

    private sealed class EmptyTrain : Train<string, Item?>
    {
        protected override Task<Either<Exception, Item?>> Junctions() =>
            Chain<EmptyJunction>().Resolve();
    }

    private sealed class LoadItem : Junction<string, Item>
    {
        public override Task<Item> Run(string input) => Task.FromResult(new Item("loaded"));
    }

    private sealed class ShortCircuitMissTrain : Train<string, Item?>
    {
        protected override Task<Either<Exception, Item?>> Junctions() =>
            ShortCircuit<NoItem>().Chain<LoadItem>().Resolve();
    }

    private sealed class StrictShortCircuitMissTrain : Train<string, Item>
    {
        protected override Task<Either<Exception, Item>> Junctions() =>
            ShortCircuit<NoItem>().Chain<LoadItem>().Resolve();
    }

    private sealed class MaybeTrain : Train<string, string?>
    {
        protected override Task<Either<Exception, string?>> Junctions() =>
            Chain<MaybeJunction>().Resolve();
    }

    private sealed class StrictTrain : Train<string, string>
    {
        protected override Task<Either<Exception, string>> Junctions() =>
            Chain<StrictJunction>().Resolve();
    }

    private sealed class MaybeCountTrain : Train<string, int?>
    {
        protected override Task<Either<Exception, int?>> Junctions() =>
            Chain<MaybeCountJunction>().Resolve();
    }

    private sealed class NarrowingTrain : Train<string, string>
    {
        protected override Task<Either<Exception, string>> Junctions() =>
            Chain<MaybeJunction>().Resolve();
    }

    private sealed class ReplacedTrain : Train<string, string?>
    {
        protected override Task<Either<Exception, string?>> Junctions() =>
            Chain<FoundJunction>().Chain<MaybeJunction>().Resolve();
    }
}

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

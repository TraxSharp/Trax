using System.Globalization;
using AwesomeAssertions;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Core.Monad;
using Trax.Core.Train;
using Trax.Testing;

namespace Trax.Core.Tests.Unit.UnitTests.Train;

/// <summary>
/// Inline steps, <c>Chain("Name", lambda)</c>, and classes whose <c>Run</c> parameters are bound
/// one by one: each is a named step that reads its parameters from Memory, records what it
/// returns there, and is read, numbered and verified as a junction class is.
/// </summary>
public class InlineStepTests : TestSetup
{
    [Test]
    public async Task InlineSteps_RunInOrder_ThroughMemory()
    {
        var result = await new PricingTrain().Run(new Order("o-1", 10m, 3));

        result.Should().Be(new Receipt("o-1", 30m, "30.00"));
    }

    [Test]
    public void InlineSteps_AreDeclaredByName_WithWhatTheyReadAndReturn()
    {
        var steps = new PricingTrain().DeclaredChain().Steps;

        steps[0].Name.Should().Be("Total");
        steps[0].Junction.Should().BeNull("an inline step names no junction class");
        steps[0].In.Should().Be(typeof(Order));
        steps[0].Out.Should().Be(typeof(decimal));
        steps[1].Name.Should().Be("Receipt");
        steps[1]
            .In.Should()
            .Be(typeof((Order, decimal)), "a step reading two values shows them as a tuple");
        steps[1].Out.Should().Be(typeof(Receipt));
    }

    [Test]
    public void InlineSteps_AreNodesOfTheGraph_UnderTheirNames()
    {
        var train = new PricingTrain();
        var graph = ChainGraph.From(
            train.DeclaredChain(),
            train.GetType(),
            typeof(Order),
            typeof(Receipt)
        );

        graph.Nodes.Select(n => (n.Id, n.Junction)).Should().StartWith([("Total#0", "Total")]);
        graph.Nodes[1].Id.Should().Be("Receipt#0");
        graph.Nodes[1].Junction.Should().Be("Receipt");
    }

    [Test]
    public void InlineSteps_Verify_Clean()
    {
        var faults = ChainVerification.Verify(
            new PricingTrain().DeclaredChain(),
            typeof(Order),
            typeof(Receipt)
        );

        faults.Should().BeEmpty();
    }

    [Test]
    public void AParameterNothingSupplies_IsAFault_NamingTheStep()
    {
        var faults = ChainVerification.Verify(
            new NeedsAClockTrain().DeclaredChain(),
            typeof(Order),
            typeof(Receipt)
        );

        faults.Should().ContainSingle(f => f.Reason.Contains("IRates", StringComparison.Ordinal));
        faults[0].StepIndex.Should().Be(0);
    }

    [Test]
    public void AParameterTheContainerSupplies_IsNoFault()
    {
        var faults = ChainVerification.Verify(
            new NeedsAClockTrain().DeclaredChain(),
            typeof(Order),
            typeof(Receipt),
            type => type == typeof(IRates)
        );

        faults.Should().BeEmpty();
    }

    [Test]
    public async Task AParameterNothingSupplies_FailsTheRun_NamingTheStep()
    {
        var result = await new NeedsAClockTrain().RunEither(new Order("o-1", 1m, 1));

        result.IsLeft.Should().BeTrue();
        result
            .Swap()
            .ValueUnsafe()
            .Message.Should()
            .StartWith("Step 'Convert' (train 'NeedsAClockTrain') needs 'IRates' as a parameter");
    }

    [Test]
    public async Task ACapturingLambda_IsRefusedWhenRead_AndFailsWhenRun()
    {
        var refusals = new CapturingTrain().DeclaredChain().Refusals;

        refusals.Should().ContainSingle().Which.Should().Contain("captures state");

        var result = await new CapturingTrain().RunEither(new Order("o-1", 1m, 1));
        result.IsLeft.Should().BeTrue();
        result.Swap().ValueUnsafe().Should().BeOfType<TrainException>();
    }

    [Test]
    public void ANameThatIsNotAName_IsRefused()
    {
        new BadlyNamedTrain()
            .DeclaredChain()
            .Refusals.Should()
            .ContainSingle()
            .Which.Should()
            .Contain("is not a name");
    }

    [Test]
    public void TwoInlineStepsOfTheSameName_AreRefused()
    {
        new SameNameTwiceTrain()
            .DeclaredChain()
            .Refusals.Should()
            .ContainSingle()
            .Which.Should()
            .Contain("both named 'Total'");
    }

    [Test]
    public async Task AStepThatThrows_FailsTheRun_WithItsOwnException_AndItsName()
    {
        var result = await new ThrowingTrain().RunEither(new Order("o-1", 1m, 1));

        var failure = result.Swap().ValueUnsafe();
        failure.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("no");
        ((TrainExceptionData)failure.Data["TrainExceptionData"].NotNull())
            .Junction.Should()
            .Be("Explode");
    }

    [Test]
    public async Task AStepThatAnswersNull_FailsTheRun_UnlessItsOutputIsNullable()
    {
        var result = await new NullAnsweringTrain().RunEither(new Order("o-1", 1m, 1));

        result.Swap().ValueUnsafe().Message.Should().Contain("answered null");
    }

    [Test]
    public async Task AStepWhoseOutputIsNullable_MayAnswerNull()
    {
        var result = await new NullableAnswersTrain().RunEither(new Order("o-1", 1m, 1));

        (result.IsLeft ? result.Swap().ValueUnsafe().Message : "")
            .Should()
            .BeEmpty("every step declares a nullable output");
        result.ValueUnsafe().Should().Be(new Order("o-1", 1m, 1));
    }

    [Test]
    public async Task AStepReturningAListOfNullables_StillMayNotAnswerNull()
    {
        var result = await new NullListTrain().RunEither(new Order("o-1", 1m, 1));

        result.IsLeft.Should().BeTrue();
        result
            .Swap()
            .ValueUnsafe()
            .Message.Should()
            .Contain("answered null", "List<Receipt?> is not a nullable output, its elements are");
    }

    [Test]
    public async Task AStepReturningNothing_RunsAndLeavesMemoryAsItWas()
    {
        AsyncNothingTrain.Seen = null;

        var result = await new AsyncNothingTrain().Run(new Order("o-2", 2m, 1));

        result.Should().Be(new Order("o-2", 2m, 1));
        AsyncNothingTrain.Seen.Should().Be("o-2");
    }

    [Test]
    public async Task AClassWithABoundRun_RunsWithoutABaseType()
    {
        var result = await new BoundClassTrain().Run(new Order("o-3", 2m, 2));

        result.Should().Be(new Receipt("o-3", 4m, "4.00"));
    }

    [Test]
    public void AClassWithABoundRun_IsDeclaredUnderItsTypeName()
    {
        var steps = new BoundClassTrain().DeclaredChain().Steps;

        steps[1].Junction.Should().Be(typeof(WriteReceipt));
        steps[1].Name.Should().Be("WriteReceipt");
        steps[1].In.Should().Be(typeof((Order, decimal)));
        steps[1].Out.Should().Be(typeof(Receipt));
    }

    [Test]
    public void AClassWithTwoRunMethods_IsRefused()
    {
        new TwoRunsTrain()
            .DeclaredChain()
            .Refusals.Should()
            .ContainSingle()
            .Which.Should()
            .Contain("2 public Run methods");
    }

    public sealed record Order(string Id, decimal Price, int Quantity);

    public sealed record Receipt(string OrderId, decimal Total, string Shown);

    public interface IRates
    {
        decimal Rate { get; }
    }

    private static string Show(decimal total) =>
        total.ToString("0.00", CultureInfo.InvariantCulture);

    private sealed class PricingTrain : Train<Order, Receipt>
    {
        protected override Task<Either<Exception, Receipt>> Junctions() =>
            Chain("Total", (Order o) => o.Price * o.Quantity)
                .Chain(
                    "Receipt",
                    (Order o, decimal total, CancellationToken ct) =>
                        Task.FromResult(new Receipt(o.Id, total, Show(total)))
                )
                .Resolve();
    }

    private sealed class NeedsAClockTrain : Train<Order, Receipt>
    {
        protected override Task<Either<Exception, Receipt>> Junctions() =>
            Chain("Convert", (Order o, IRates rates) => o.Price * rates.Rate)
                .Chain("Receipt", (Order o, decimal total) => new Receipt(o.Id, total, ""))
                .Resolve();
    }

    private sealed class CapturingTrain : Train<Order, Receipt>
    {
        private readonly string _shown = "captured";

        protected override Task<Either<Exception, Receipt>> Junctions() =>
            Chain("Receipt", (Order o) => new Receipt(o.Id, o.Price, _shown)).Resolve();
    }

    private sealed class BadlyNamedTrain : Train<Order, Receipt>
    {
        protected override Task<Either<Exception, Receipt>> Junctions() =>
            Chain("make receipt", (Order o) => new Receipt(o.Id, o.Price, "")).Resolve();
    }

    private sealed class SameNameTwiceTrain : Train<Order, Receipt>
    {
        protected override Task<Either<Exception, Receipt>> Junctions() =>
            Chain("Total", (Order o) => o.Price)
                .Chain("Total", (Order o) => o.Price * 2)
                .Chain("Receipt", (Order o, decimal total) => new Receipt(o.Id, total, ""))
                .Resolve();
    }

    private sealed class ThrowingTrain : Train<Order, Receipt>
    {
        protected override Task<Either<Exception, Receipt>> Junctions() =>
            Chain("Explode", Explode).Resolve();

        private static Receipt Explode(Order order) => throw new InvalidOperationException("no");
    }

    private sealed class NullAnsweringTrain : Train<Order, Receipt>
    {
        protected override Task<Either<Exception, Receipt>> Junctions() =>
            Chain("Nothing", Nothing).Resolve();

        private static Receipt Nothing(Order order) => Null.Of<Receipt>();
    }

    private sealed class NullableAnswersTrain : Train<Order, Order>
    {
        protected override Task<Either<Exception, Order>> Junctions() =>
            Chain("Maybe", Maybe)
                .Chain("MaybeLater", MaybeLater)
                .Chain("MaybeValue", MaybeValue)
                .Chain("MaybeList", MaybeList)
                .Chain("MaybeListLater", MaybeListLater)
                .Chain<MaybeReceipt>()
                .Resolve();

        private static Receipt? Maybe(Order order) => null;

        private static Task<Receipt?> MaybeLater(Order order) => Task.FromResult<Receipt?>(null);

        private static ValueTask<Receipt?> MaybeValue(Order order) =>
            ValueTask.FromResult<Receipt?>(null);

        private static List<Receipt>? MaybeList(Order order) => null;

        private static Task<List<Receipt>?> MaybeListLater(Order order) =>
            Task.FromResult<List<Receipt>?>(null);
    }

    private sealed class MaybeReceipt
    {
        public Receipt? Run(Order order) => null;
    }

    private sealed class NullListTrain : Train<Order, Order>
    {
        protected override Task<Either<Exception, Order>> Junctions() =>
            Chain("Receipts", Receipts).Resolve();

        private static List<Receipt?> Receipts(Order order) => Null.Of<List<Receipt?>>();
    }

    private sealed class AsyncNothingTrain : Train<Order, Order>
    {
        public static string? Seen { get; set; }

        protected override Task<Either<Exception, Order>> Junctions() =>
            Chain("Note", Note).Resolve();

        private static Task Note(Order order)
        {
            Seen = order.Id;
            return Task.CompletedTask;
        }
    }

    private sealed class BoundClassTrain : Train<Order, Receipt>
    {
        protected override Task<Either<Exception, Receipt>> Junctions() =>
            Chain("Total", (Order o) => o.Price * o.Quantity).Chain<WriteReceipt>().Resolve();
    }

    private sealed class WriteReceipt
    {
        public Receipt Run(Order order, decimal total) => new(order.Id, total, Show(total));
    }

    private sealed class TwoRunsTrain : Train<Order, Receipt>
    {
        protected override Task<Either<Exception, Receipt>> Junctions() =>
            Chain<TwoRuns>().Resolve();
    }

    private sealed class TwoRuns
    {
        public Receipt Run(Order order) => new(order.Id, 0m, "");

        public Receipt Run(Order order, decimal total) => new(order.Id, total, "");
    }
}

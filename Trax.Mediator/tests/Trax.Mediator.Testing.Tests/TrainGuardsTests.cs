using Trax.Mediator.Testing;

namespace Trax.Mediator.Testing.Tests;

[TestFixture]
public class TrainGuardsTests
{
    [Test]
    public void EveryTrainHasInterface_FlagsTrainsMissingInterface()
    {
        var result = TrainGuards.EveryTrainHasInterface([
            typeof(GoodTrain).Assembly,
            BadTrainAssembly.Instance,
        ]);

        result
            .Inspected.Should()
            .BeGreaterThanOrEqualTo(2, "GoodTrain and BadTrain are both trains");
        result.Offenders.Should().Contain(o => o.Contains("BadTrain"));
        result.Offenders.Should().NotContain(o => o.Contains(nameof(GoodTrain)));
    }

    [Test]
    public void EveryTrainHasInterface_CountsATrainThatImplementsItsInterfaceDirectly()
    {
        var result = TrainGuards.EveryTrainHasInterface([typeof(DirectTrain).Assembly]);

        result
            .Inspected.Should()
            .Be(
                5,
                "GoodTrain, DifferentlyNamedTrain, DirectTrain and the hosted tests' GreetTrain and "
                    + "FarewellTrain are all trains the registry scans"
            );
        result.Offenders.Should().BeEmpty();
    }

    [Test]
    public void EveryTrainHasInterface_AcceptsAnyTrainInterfaceTheRegistryAccepts()
    {
        var result = TrainGuards.EveryTrainHasInterface([typeof(DifferentlyNamedTrain).Assembly]);

        result
            .Offenders.Should()
            .NotContain(
                o => o.Contains(nameof(DifferentlyNamedTrain)),
                "the registry registers it under IRenamedContract, its own train interface"
            );
    }

    [Test]
    public void EveryTrainHasInterface_FlagsATrainWithOnlyTheSharedInterface()
    {
        var result = TrainGuards.EveryTrainHasInterface([BadTrainAssembly.Instance]);

        result
            .Offenders.Should()
            .Contain(
                o => o.Contains("DirectOnlyTrain"),
                "with nothing more specific than IServiceTrain<,> it has no name of its own"
            );
    }

    [Test]
    public void EveryTrainHasInterface_FlagsATrainWithTwoUnrelatedTrainInterfaces()
    {
        var result = TrainGuards.EveryTrainHasInterface([BadTrainAssembly.Instance]);

        result
            .Offenders.Should()
            .Contain(o =>
                o.Contains("TwoFacedTrain") && o.Contains("IFirstFace") && o.Contains("ISecondFace")
            );
    }
}

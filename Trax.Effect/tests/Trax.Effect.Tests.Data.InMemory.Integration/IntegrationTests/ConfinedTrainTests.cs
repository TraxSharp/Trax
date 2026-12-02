using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Enums;
using Trax.Effect.Extensions;
using Trax.Effect.Models.Metadata;
using Trax.Effect.Models.Metadata.DTOs;
using Trax.Effect.Services.EffectJunction;
using Trax.Effect.Services.ServiceTrain;
using Trax.Effect.Tests.Data.InMemory.Integration.Fixtures;

namespace Trax.Effect.Tests.Data.InMemory.Integration.IntegrationTests;

/// <summary>
/// A train confined by a <see cref="TraxConfinedAttribute"/> runs none of its own code in a
/// process without the host service it names: not its junctions, not <c>OnStarted</c>, not its
/// queue hooks, by <c>Run</c> or by <c>RunEither</c>.
/// </summary>
public class ConfinedTrainTests : TestSetup
{
    public override ServiceProvider ConfigureServices(IServiceCollection services) =>
        services
            .AddSingleton<RunLog>()
            .AddSingleton<PresentHost>()
            .AddScopedTraxRoute<IConfinedElsewhereTrain, ConfinedElsewhereTrain>()
            .AddScopedTraxRoute<IDerivedFromConfinedTrain, DerivedFromConfinedTrain>()
            .AddScopedTraxRoute<IConfinedHereTrain, ConfinedHereTrain>()
            .BuildServiceProvider();

    private RunLog Log => Scope.ServiceProvider.GetRequiredService<RunLog>();

    public override async Task TestSetUp()
    {
        await base.TestSetUp().ConfigureAwait(false);
        Log.Entries.Clear();
    }

    [Test]
    public async Task Run_OutsideItsHost_IsRefusedBeforeAnyOfItsCode()
    {
        var train = (ConfinedElsewhereTrain)
            Scope.ServiceProvider.GetRequiredService<IConfinedElsewhereTrain>();

        var act = () => train.Run(Unit.Default, CancellationToken.None);

        await act.Should().ThrowAsync<TrainException>().WithMessage("*confined to AbsentHost*");
        Log.Entries.Should().BeEmpty("neither OnStarted nor a junction may run outside the host");
        train.Metadata.NotNull().TrainState.Should().Be(TrainState.Failed);
    }

    [Test]
    public async Task RunEither_OutsideItsHost_IsRefused()
    {
        var train = (ConfinedElsewhereTrain)
            Scope.ServiceProvider.GetRequiredService<IConfinedElsewhereTrain>();

        var act = () => train.RunEither(Unit.Default);

        await act.Should().ThrowAsync<TrainException>().WithMessage("*confined to AbsentHost*");
        Log.Entries.Should().BeEmpty();
    }

    [Test]
    public void QueueHooks_OutsideItsHost_AreRefused()
    {
        var train = (ConfinedElsewhereTrain)
            Scope.ServiceProvider.GetRequiredService<IConfinedElsewhereTrain>();

        var act = () => train.EnterQueueHooks(Queued());

        act.Should().Throw<TrainException>().WithMessage("*confined to AbsentHost*");
    }

    [Test]
    public async Task Run_OfAClassDerivedFromAConfinedTrain_IsRefusedToo()
    {
        var train = Scope.ServiceProvider.GetRequiredService<IDerivedFromConfinedTrain>();

        var act = () => train.Run(Unit.Default, CancellationToken.None);

        await act.Should().ThrowAsync<TrainException>().WithMessage("*confined to AbsentHost*");
        Log.Entries.Should().BeEmpty();
    }

    [Test]
    public async Task Run_InItsHost_Runs()
    {
        var train = Scope.ServiceProvider.GetRequiredService<IConfinedHereTrain>();

        await train.Run(Unit.Default, CancellationToken.None);

        Log.Entries.Should().Equal("OnStarted", "junction");
    }

    [Test]
    public void DeclaredChain_OutsideItsHost_IsStillRead()
    {
        // The host's startup check reads every chain, the confined ones included.
        var train = (ConfinedElsewhereTrain)
            Scope.ServiceProvider.GetRequiredService<IConfinedElsewhereTrain>();

        var act = () => train.DeclaredChain();

        act.Should().NotThrow();
    }

    private static Metadata Queued() =>
        Metadata.Create(
            new CreateMetadata
            {
                Name = typeof(IConfinedElsewhereTrain).FullName.NotNull(),
                ExternalId = Guid.NewGuid().ToString("N"),
                Input = Unit.Default,
            },
            TestTime.Clock
        );

    public sealed class RunLog
    {
        public IList<string> Entries { get; } = new List<string>();
    }

    public sealed record PresentHost;

    public sealed record AbsentHost;

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class ConfinedToAttribute(Type host) : TraxConfinedAttribute
    {
        public override Type Host { get; } = host;

        public override string Refusal(Type train) => $"{train.Name} is confined to {Host.Name}.";
    }

    public sealed class RecordRun(RunLog log) : EffectJunction<Unit, Unit>
    {
        public override Task<Unit> Run(Unit input)
        {
            log.Entries.Add("junction");
            return Task.FromResult(Unit.Default);
        }
    }

    public interface IConfinedElsewhereTrain : IServiceTrain<Unit, Unit>;

    [ConfinedTo(typeof(AbsentHost))]
    public class ConfinedElsewhereTrain : ServiceTrain<Unit, Unit>, IConfinedElsewhereTrain
    {
        protected override Task<Either<Exception, Unit>> Junctions() =>
            Chain<RecordRun>().Resolve();

        protected override Task OnStarted(Metadata metadata, CancellationToken ct)
        {
            ServiceProvider.NotNull().GetRequiredService<RunLog>().Entries.Add("OnStarted");
            return Task.CompletedTask;
        }
    }

    public interface IDerivedFromConfinedTrain : IServiceTrain<Unit, Unit>;

    public sealed class DerivedFromConfinedTrain
        : ConfinedElsewhereTrain,
            IDerivedFromConfinedTrain;

    public interface IConfinedHereTrain : IServiceTrain<Unit, Unit>;

    [ConfinedTo(typeof(PresentHost))]
    public sealed class ConfinedHereTrain : ServiceTrain<Unit, Unit>, IConfinedHereTrain
    {
        protected override Task<Either<Exception, Unit>> Junctions() =>
            Chain<RecordRun>().Resolve();

        protected override Task OnStarted(Metadata metadata, CancellationToken ct)
        {
            ServiceProvider.NotNull().GetRequiredService<RunLog>().Entries.Add("OnStarted");
            return Task.CompletedTask;
        }
    }
}

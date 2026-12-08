using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Core.Junction;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Enums;
using Trax.Effect.Extensions;
using Trax.Effect.Models.Metadata.DTOs;
using Trax.Effect.Services.ServiceTrain;
using Trax.Effect.Tests.Data.InMemory.Integration.Fixtures;
using Metadata = Trax.Effect.Models.Metadata.Metadata;

namespace Trax.Effect.Tests.Data.InMemory.Integration.IntegrationTests;

public class JunctionsApiTests : TestSetup
{
    public override ServiceProvider ConfigureServices(IServiceCollection services) =>
        services
            .AddScopedTraxRoute<IJunctionsTrain, JunctionsTrain>()
            .AddScopedTraxRoute<IJunctionsMultiTrain, JunctionsMultiTrain>()
            .AddScopedTraxRoute<IJunctionsFailingTrain, JunctionsFailingTrain>()
            .AddScopedTraxRoute<IMaybeTrain, MaybeTrain>()
            .AddScopedTraxRoute<IStrictTrain, StrictTrain>()
            .BuildServiceProvider();

    #region Junctions API — happy path

    [Test]
    public async Task Junctions_SingleChain_ReturnsOutput()
    {
        var train = Scope.ServiceProvider.GetRequiredService<IJunctionsTrain>();

        var result = await train.Run("hello");

        result.Should().Be(5);
    }

    [Test]
    public async Task Junctions_MultipleChains_ReturnsOutput()
    {
        var train = Scope.ServiceProvider.GetRequiredService<IJunctionsMultiTrain>();

        var result = await train.Run("hello");

        result.Should().Be("5");
    }

    [Test]
    public async Task Junctions_MetadataTracked()
    {
        var train = Scope.ServiceProvider.GetRequiredService<IJunctionsTrain>();

        await train.Run("hello");

        var serviceTrain = (ServiceTrain<string, int>)train;
        serviceTrain.Metadata.Should().NotBeNull();
        serviceTrain.Metadata.NotNull().TrainState.Should().Be(TrainState.Completed);
    }

    #endregion

    #region Junctions API — failure path

    [Test]
    public async Task Junctions_JunctionThrows_SetsFailedState()
    {
        var train = Scope.ServiceProvider.GetRequiredService<IJunctionsFailingTrain>();

        var act = async () => await train.Run("hello").ConfigureAwait(false);

        await act.Should().ThrowAsync<Exception>();

        var serviceTrain = (ServiceTrain<string, int>)train;
        serviceTrain.Metadata.Should().NotBeNull();
        serviceTrain.Metadata.NotNull().TrainState.Should().Be(TrainState.Failed);
    }

    [Test]
    public async Task Junctions_NullableOutputAnswersNull_Completes()
    {
        var train = Scope.ServiceProvider.GetRequiredService<IMaybeTrain>();

        var result = await train.Run("unknown");

        result.Should().BeNull();
        ((MaybeTrain)train).Metadata.NotNull().TrainState.Should().Be(TrainState.Completed);
    }

    [Test]
    public async Task Junctions_NonNullOutputAnswersNull_Fails()
    {
        var train = Scope.ServiceProvider.GetRequiredService<IStrictTrain>();

        var act = async () => await train.Run("unknown").ConfigureAwait(false);

        (await act.Should().ThrowAsync<TrainException>())
            .Which.Message.Should()
            .Contain("is not nullable");
        ((StrictTrain)train).Metadata.NotNull().TrainState.Should().Be(TrainState.Failed);
    }

    #endregion

    #region Fakes

    private sealed class MaybeJunction : Junction<string, string?>
    {
        public override Task<string?> Run(string input) => Task.FromResult<string?>(null);
    }

    private sealed class StrictJunction : Junction<string, string>
    {
        public override Task<string> Run(string input) => Task.FromResult(Null.Of<string>());
    }

    private sealed class MaybeTrain : ServiceTrain<string, string?>, IMaybeTrain
    {
        protected override Task<Either<Exception, string?>> Junctions() =>
            Chain<MaybeJunction>().Resolve();
    }

    private interface IMaybeTrain : IServiceTrain<string, string?>;

    private sealed class StrictTrain : ServiceTrain<string, string>, IStrictTrain
    {
        protected override Task<Either<Exception, string>> Junctions() =>
            Chain<StrictJunction>().Resolve();
    }

    private interface IStrictTrain : IServiceTrain<string, string>;

    private sealed class StringLengthJunction : Junction<string, int>
    {
        public override async Task<int> Run(string input) => input.Length;
    }

    private sealed class IntToStringJunction : Junction<int, string>
    {
        public override async Task<string> Run(int input) =>
            input.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class ThrowingJunction : Junction<string, int>
    {
        public override Task<int> Run(string input) =>
            throw new InvalidOperationException("junction failed");
    }

    private sealed class JunctionsTrain : ServiceTrain<string, int>, IJunctionsTrain
    {
        protected override Task<Either<Exception, int>> Junctions() =>
            Chain<StringLengthJunction>().Resolve();
    }

    private interface IJunctionsTrain : IServiceTrain<string, int>;

    private sealed class JunctionsMultiTrain : ServiceTrain<string, string>, IJunctionsMultiTrain
    {
        protected override Task<Either<Exception, string>> Junctions() =>
            Chain<StringLengthJunction>().Chain<IntToStringJunction>().Resolve();
    }

    private interface IJunctionsMultiTrain : IServiceTrain<string, string>;

    private sealed class JunctionsFailingTrain : ServiceTrain<string, int>, IJunctionsFailingTrain
    {
        protected override Task<Either<Exception, int>> Junctions() =>
            Chain<ThrowingJunction>().Resolve();
    }

    private interface IJunctionsFailingTrain : IServiceTrain<string, int>;

    #endregion
}

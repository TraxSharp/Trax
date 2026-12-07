using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Core.Junction;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Extensions;
using Trax.Effect.Models.Metadata;
using Trax.Effect.Services.FailureRedactor;
using Trax.Effect.Services.ServiceTrain;
using Trax.Effect.Tests.Data.InMemory.Integration.Fixtures;

namespace Trax.Effect.Tests.Data.InMemory.Integration.IntegrationTests;

/// <summary>
/// A host registers an <see cref="IFailureRedactor"/> to keep text an exception message quotes
/// out of the run's stored failure. A train's failure goes through it before the row is written.
/// </summary>
public class FailureRedactorTests : TestSetup
{
    public override ServiceProvider ConfigureServices(IServiceCollection services) =>
        services
            .AddSingleton<IFailureRedactor, SecretRedactor>()
            .AddScopedTraxRoute<ILeakyTrain, LeakyTrain>()
            .BuildServiceProvider();

    [Test]
    public async Task A_trains_failure_is_redacted_before_it_is_stored()
    {
        var train = (LeakyTrain)Scope.ServiceProvider.GetRequiredService<ILeakyTrain>();

        var act = async () =>
            await train.Run(Unit.Default, CancellationToken.None).ConfigureAwait(false);
        var thrown = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;

        thrown
            .Message.Should()
            .Contain("hunter2", "the caller still gets the original exception, unchanged");

        var context = Scope.ServiceProvider.GetRequiredService<IDataContext>();
        var stored = await context
            .Metadatas.AsNoTracking()
            .SingleAsync(m => m.Id == train.Metadata.NotNull().Id, CancellationToken.None)
            .ConfigureAwait(false);

        stored.FailureReason.Should().Be("could not connect with Password=***");
        stored.StackTrace.Should().NotContain("hunter2");
        train.SeenReason.Should().Be("could not connect with Password=***");
    }

    public sealed class SecretRedactor : IFailureRedactor
    {
        public string RedactMessage(string message) =>
            message.Replace("hunter2", "***", StringComparison.Ordinal);

        public string? RedactStackTrace(string stackTrace) =>
            stackTrace.Replace("hunter2", "***", StringComparison.Ordinal);
    }

    public class LeakyJunction : Junction<Unit, Unit>
    {
        public override Task<Unit> Run(Unit input) =>
            throw new InvalidOperationException("could not connect with Password=hunter2");
    }

    public interface ILeakyTrain : IServiceTrain<Unit, Unit>;

    public class LeakyTrain : ServiceTrain<Unit, Unit>, ILeakyTrain
    {
        public string? SeenReason { get; private set; }

        protected override Task<Either<Exception, Unit>> Junctions() =>
            Chain<LeakyJunction>().Resolve();

        protected override Task OnFailed(
            Metadata metadata,
            Exception exception,
            CancellationToken ct
        )
        {
            SeenReason = metadata.FailureReason;
            return Task.CompletedTask;
        }
    }
}

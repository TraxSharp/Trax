using System.Collections.Concurrent;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Data.JunctionEvents;
using Trax.Effect.Extensions;
using Trax.Effect.Services.EffectJunction;
using Trax.Effect.Services.JunctionEffectProvider;
using Trax.Effect.Services.JunctionEffectProviderFactory;
using Trax.Effect.Services.ServiceTrain;
using Trax.Effect.Services.TrainEventBroadcaster;
using Trax.Effect.Utils;

namespace Trax.Effect.Tests.Data.InMemory.Integration.IntegrationTests;

/// <summary>
/// An inline step, and a class whose <c>Run</c> parameters are bound one by one, run in a service
/// train as a junction class does: each is published as a junction event under its name, the
/// junction effects see it under that name with what it read, and its output is masked for the
/// log where its type marks a member <c>[TraxSensitive]</c>.
/// </summary>
public class InlineStepRecordingTests
{
    private const string RefundSecret = "refund-ref-55e1";

    private static readonly CapturingHandler Handler = new();
    private static readonly SeenJunctions Seen = new();

    private ServiceProvider? _provider;

    [OneTimeSetUp]
    public void Build() =>
        _provider = new ServiceCollection()
            .AddSingleton<IRefunds, FakeRefunds>()
            .AddSingleton<IJunctionEventHandler>(Handler)
            .AddScopedTraxRoute<IRefundTrain, RefundTrain>()
            .AddTrax(trax =>
                trax.AddEffects(effects =>
                    effects.UseInMemory().AddJunctionEvents().AddJunctionEffect(Seen)
                )
            )
            .BuildServiceProvider();

    [OneTimeTearDown]
    public async Task Dispose()
    {
        if (_provider is not null)
            await _provider.DisposeAsync();
    }

    [Test]
    public async Task TheRun_RecordsEachStepByItsName_WithItsOutput()
    {
        var scope = _provider.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var train = scope.ServiceProvider.GetRequiredService<IRefundTrain>();

        var outcome = await train.Run(new RefundCase("o-1", 12.5m)).ConfigureAwait(false);

        outcome.Should().Be(new RefundOutcome("o-1", 12.5m, RefundSecret));

        await _provider
            .NotNull()
            .GetRequiredService<JunctionRunWriter>()
            .FlushAsync(CancellationToken.None)
            .ConfigureAwait(false);
        var metadataId = ((ServiceTrain<RefundCase, RefundOutcome>)(object)train)
            .Metadata.NotNull()
            .Id;

        Handler
            .For(metadataId)
            .Select(e => (e.EventType, e.Junction.NotNull().Name))
            .Should()
            .Equal(
                ("JunctionStarted", "RefundInFull"),
                ("JunctionCompleted", "RefundInFull"),
                ("JunctionStarted", nameof(IssueRefund)),
                ("JunctionCompleted", nameof(IssueRefund))
            );

        Seen.For(metadataId)
            .Should()
            .Equal(
                ("RefundInFull", typeof(RefundCase), """{"amount":12.5,"why":"in full"}"""),
                (
                    nameof(IssueRefund),
                    typeof((RefundCase, RefundAmount)),
                    """{"orderId":"o-1","amount":12.5,"refundId":{"_redacted":true}}"""
                )
            );
    }

    public sealed record RefundCase(string OrderId, decimal Paid);

    public sealed record RefundAmount(decimal Amount, string Why);

    public sealed record RefundOutcome(
        string OrderId,
        decimal Amount,
        [property: TraxSensitive] string RefundId
    );

    public interface IRefunds
    {
        Task<string> Refund(string orderId, decimal amount, CancellationToken cancellationToken);
    }

    public interface IRefundTrain : IServiceTrain<RefundCase, RefundOutcome>;

    public sealed class RefundTrain : ServiceTrain<RefundCase, RefundOutcome>, IRefundTrain
    {
        protected override Task<Either<Exception, RefundOutcome>> Junctions() =>
            Chain("RefundInFull", (RefundCase r) => new RefundAmount(r.Paid, "in full"))
                .Chain<IssueRefund>()
                .Resolve();
    }

    public sealed class IssueRefund(IRefunds refunds)
    {
        public async Task<RefundOutcome> Run(
            RefundCase refund,
            RefundAmount amount,
            CancellationToken cancellationToken
        ) =>
            new(
                refund.OrderId,
                amount.Amount,
                await refunds
                    .Refund(refund.OrderId, amount.Amount, cancellationToken)
                    .ConfigureAwait(false)
            );
    }

    private sealed class FakeRefunds : IRefunds
    {
        public Task<string> Refund(
            string orderId,
            decimal amount,
            CancellationToken cancellationToken
        ) => Task.FromResult(RefundSecret);
    }

    /// <summary>
    /// What each junction looked like to a junction effect: its recorded name and input, and its
    /// output written as the junction logger writes it.
    /// </summary>
    private sealed class SeenJunctions : IJunctionEffectProviderFactory, IJunctionEffectProvider
    {
        private readonly ConcurrentQueue<(long Run, string Name, Type Input, string Output)> _seen =
            new();

        public List<(string Name, Type Input, string Output)> For(long metadataId) =>
            _seen.Where(s => s.Run == metadataId).Select(s => (s.Name, s.Input, s.Output)).ToList();

        public IJunctionEffectProvider Create() => this;

        public Task BeforeJunctionExecution<TIn, TOut, TTrainIn, TTrainOut>(
            EffectJunction<TIn, TOut> effectJunction,
            ServiceTrain<TTrainIn, TTrainOut> serviceTrain,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task AfterJunctionExecution<TIn, TOut, TTrainIn, TTrainOut>(
            EffectJunction<TIn, TOut> effectJunction,
            ServiceTrain<TTrainIn, TTrainOut> serviceTrain,
            CancellationToken cancellationToken
        )
        {
            var metadata = effectJunction.Metadata.NotNull();
            _seen.Enqueue(
                (
                    serviceTrain.Metadata.NotNull().Id,
                    metadata.Name,
                    metadata.InputType,
                    JsonSerializer.Serialize<object?>(
                        effectJunction.Result.ValueUnsafe(),
                        TraxLogSerialization.ForLogging(
                            TraxJsonSerializationOptions.JunctionLogging
                        )
                    )
                )
            );
            return Task.CompletedTask;
        }

        public void Dispose() { }
    }
}

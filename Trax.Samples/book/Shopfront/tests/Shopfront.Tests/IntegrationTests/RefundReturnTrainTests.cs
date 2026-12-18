using Microsoft.Extensions.DependencyInjection;
using Shopfront.Extensions;
using Shopfront.Payments;
using Shopfront.Staff;
using Shopfront.Trains.RefundReturn;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Core.Extensions;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Mediator.Extensions;
using Trax.Mediator.Services.TrainBus;

namespace Shopfront.Tests.IntegrationTests;

// The refund run on its own, in memory, with no database: each answer the return reader gives, and where it leads.
// The retries, the replayed answers and the checkpoint are the scheduler's, and the recorder in
// book/ShopfrontRecordings runs them against the hub and the worker.
[TestFixture]
public class RefundReturnTrainTests
{
    private const string AdasOrder = "5d0c4b1e-8f8a-4c39-9a51-3e1f0b6f2a10";
    private ServiceProvider? _provider;
    private readonly List<string> _toStaff = [];

    [SetUp]
    public void BuildTheContainer()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddShopfront(TestDatabase.ConnectionString);
        services.AddSingleton<IStaffNotifier>(new ListStaffNotifier(_toStaff));
        services.AddTrax(trax =>
            trax.AddEffects(effects => effects.UseInMemory())
                .AddMediator(typeof(IRefundReturnTrain).Assembly)
        );
        _provider = services.BuildServiceProvider();
        _toStaff.Clear();
    }

    [TearDown]
    public async ValueTask DisposeTheContainer()
    {
        if (_provider is not null)
            await _provider.DisposeAsync().ConfigureAwait(false);
    }

    private Task<RefundOutcome> Refund(string reason, decimal paid) =>
        _provider
            .NotNull()
            .GetRequiredService<ITrainBus>()
            .RunAsync<RefundOutcome>(
                new RefundReturnInput
                {
                    OrderId = AdasOrder,
                    CustomerId = "TraxJwt:ada",
                    Reason = reason,
                    Paid = paid,
                    TransactionId = "tx_test",
                }
            );

    private FakePaymentProvider Payments =>
        _provider.NotNull().GetRequiredService<FakePaymentProvider>();

    [Test]
    public async Task RunAsync_ItArrivedBroken_RefundsEverything()
    {
        var outcome = await Refund("It arrived broken", paid: 24.00m);

        outcome.Refunded.Should().BeTrue();
        outcome.Amount.Should().Be(24.00m);
        Payments.Refunds.Should().Be(1);
    }

    [Test]
    public async Task RunAsync_SheChangedHerMind_KeepsTheReturnPostage()
    {
        var outcome = await Refund("I changed my mind", paid: 24.00m);

        outcome.Refunded.Should().BeTrue();
        outcome.Amount.Should().Be(19.05m);
    }

    [Test]
    public async Task RunAsync_ALargeRefund_WaitsForStaff()
    {
        var outcome = await Refund("It arrived broken", paid: 240.00m);

        outcome.Refunded.Should().BeFalse();
        Payments.Refunds.Should().Be(0);
        _toStaff.Should().ContainSingle().Which.Should().Contain("waits for a person");
    }

    private sealed class ListStaffNotifier(List<string> messages) : IStaffNotifier
    {
        public Task Notify(string message, CancellationToken cancellationToken)
        {
            messages.Add(message);
            return Task.CompletedTask;
        }
    }
}

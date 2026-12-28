using Microsoft.Extensions.Logging.Abstractions;
using ShopfrontPlain.Catalogue;
using ShopfrontPlain.Payments;
using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Tests.PlaceOrder;

[TestFixture]
public class TakePaymentTests
{
    private sealed class ScriptedPaymentProvider(Exception? failWith = null) : IPaymentProvider
    {
        public List<(
            string CustomerId,
            string PaymentToken,
            decimal Amount,
            string? Key
        )> Charges { get; } = [];

        public Task<ChargeResult> Charge(
            string customerId,
            string paymentToken,
            decimal amount,
            string? idempotencyKey,
            CancellationToken cancellationToken
        )
        {
            Charges.Add((customerId, paymentToken, amount, idempotencyKey));
            return failWith is null
                ? Task.FromResult(
                    new ChargeResult("tx_test", "https://pay.example/receipts/tx_test")
                )
                : Task.FromException<ChargeResult>(failWith);
        }
    }

    private static readonly PlaceOrderInput Order = new([new OrderLine("TEE", 3)], "tok_visa");

    private static readonly PricedCart Cart = new([new PricedLine("TEE", 3, 25.00m)], 75.00m);

    // Resets the database and reserves the three T-shirts, as ReserveStock leaves them.
    [SetUp]
    public async Task ReserveTheTShirts()
    {
        await TestDatabase.Reset();
        await using var db = TestDatabase.NewContext();
        (await new Inventory(db).TryReserve([("TEE", 3)], CancellationToken.None))
            .Should()
            .BeNull();
    }

    private static async Task<Payment> Run(IPaymentProvider payments)
    {
        var db = TestDatabase.NewContext();
        await using (db.ConfigureAwait(false))
        {
            return await new TakePayment(
                payments,
                new Inventory(db),
                NullLogger<TakePayment>.Instance
            )
                .Run("ada", Order, Cart, idempotencyKey: null, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    [Test]
    public async Task Run_NotFromACheckout_ChargesWithoutAKey()
    {
        var payments = new ScriptedPaymentProvider();

        var payment = await Run(payments);

        payments.Charges.Should().Equal(("ada", "tok_visa", 75.00m, (string?)null));
        payment.Should().Be(new Payment("tx_test", 75.00m, "https://pay.example/receipts/tx_test"));
        (await TestDatabase.StockOf("TEE")).Should().Be(0);
    }

    [Test]
    public async Task Run_Declined_ThrowsTheReasonAndReleasesTheStock()
    {
        var act = () =>
            Run(
                new ScriptedPaymentProvider(new PaymentDeclinedException("The card was declined."))
            );

        await act.Should()
            .ThrowAsync<OrderRefusedException>()
            .WithMessage("The card was declined.");
        (await TestDatabase.StockOf("TEE")).Should().Be(3, "the three T-shirts are back");
    }

    [Test]
    public async Task Run_TimedOut_RethrowsAndReleasesTheStock()
    {
        var act = () => Run(new ScriptedPaymentProvider(new TimeoutException("No answer.")));

        await act.Should().ThrowExactlyAsync<TimeoutException>();
        (await TestDatabase.StockOf("TEE")).Should().Be(3, "the three T-shirts are back");
    }

    [Test]
    public async Task FakeProvider_SameKey_AnswersTheFirstChargeAgain()
    {
        var provider = new FakePaymentProvider();

        var first = await provider.Charge(
            "ada",
            "tok_visa",
            75.00m,
            "checkout:1",
            CancellationToken.None
        );
        var again = await provider.Charge(
            "ada",
            "tok_visa",
            75.00m,
            "checkout:1",
            CancellationToken.None
        );

        again.Should().Be(first, "a retry with the same key is not charged again");
    }
}

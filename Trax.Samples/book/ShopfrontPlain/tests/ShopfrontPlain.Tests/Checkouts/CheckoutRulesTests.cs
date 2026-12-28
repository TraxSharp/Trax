using ShopfrontPlain.Checkouts;
using ShopfrontPlain.Data;
using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Tests.Checkouts;

// The rules Shopfront's machine checks against its committed corpus, here checked directly.
[TestFixture]
public class CheckoutRulesTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    // Nothing here is saved: the context only collects what a move adds.
    private readonly ShopDbContext db = TestDatabase.NewContext();

    [OneTimeTearDown]
    public void DisposeTheContext() => db.Dispose();

    private Checkout InCart(params OrderLine[] lines)
    {
        var checkout = CheckoutRules.Start(db, "ada", Now);
        checkout.Lines = [.. lines];
        return checkout;
    }

    private void Fire(Checkout checkout, CheckoutTrigger trigger, CheckoutInput input) =>
        CheckoutRules.Fire(db, checkout, trigger, input, "ada", Now);

    [Test]
    public void Start_IsACartThatIsAbandonedInTwoHours()
    {
        var checkout = InCart();

        checkout.State.Should().Be(CheckoutState.Cart);
        checkout.DueAt.Should().Be(Now.AddHours(2));
    }

    [Test]
    public void SetAddress_EmptyCart_IsRefused() =>
        CheckoutRules
            .Guard(InCart(), CheckoutTrigger.SetAddress, new(Address: "1 Main St"))
            .Should()
            .Be(CheckoutRules.NeedsCartAndAddress);

    [Test]
    public void SetAddress_NoAddress_IsRefused() =>
        CheckoutRules
            .Guard(InCart(new OrderLine("MUG", 2)), CheckoutTrigger.SetAddress, new(Address: ""))
            .Should()
            .Be(CheckoutRules.NeedsCartAndAddress);

    [Test]
    public void SetAddress_LinesAndAnAddress_Holds() =>
        CheckoutRules
            .Guard(
                InCart(new OrderLine("MUG", 2)),
                CheckoutTrigger.SetAddress,
                new(Address: "1 Main St")
            )
            .Should()
            .BeNull();

    [Test]
    public void ChoosePayment_NoToken_IsRefused() =>
        CheckoutRules
            .Guard(InCart(), CheckoutTrigger.ChoosePayment, new(PaymentToken: ""))
            .Should()
            .Be(CheckoutRules.NeedsPayment);

    [Test]
    public void OnlyPlacingTheOrder_NeedsTheCustomerRole() =>
        Enum.GetValues<CheckoutTrigger>()
            .Where(CheckoutRules.CustomersOnly)
            .Should()
            .Equal(CheckoutTrigger.PlaceOrder, CheckoutTrigger.Retry);

    [Test]
    public void PlaceOrder_QueuesTheRunAndLeavesTheCart()
    {
        var checkout = CheckoutRules.Start(db, "ada", Now);
        Fire(checkout, CheckoutTrigger.SetLines, new([new("MUG", 2)]));
        Fire(checkout, CheckoutTrigger.SetAddress, new(Address: "1 Main St"));
        Fire(checkout, CheckoutTrigger.ChoosePayment, new(PaymentToken: "tok_visa"));

        Fire(checkout, CheckoutTrigger.PlaceOrder, new());

        checkout.State.Should().Be(CheckoutState.Placing);
        checkout.DueAt.Should().BeNull();
        db.Runs.Local.Should().Contain(r => r.Id == checkout.InvokedRunId);
    }

    [Test]
    public void Settle_ALateResult_ChangesNothing()
    {
        var checkout = InCart();

        CheckoutRules.Settle(db, checkout, Guid.NewGuid(), output: null, Now).Should().BeFalse();
        checkout.State.Should().Be(CheckoutState.Cart);
    }
}

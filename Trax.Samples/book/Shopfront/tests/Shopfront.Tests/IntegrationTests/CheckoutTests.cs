using Shopfront.Auth;
using Shopfront.Tests.Generated;
using Trax.Core.Extensions;

namespace Shopfront.Tests.IntegrationTests;

public class CheckoutTests : ShopHubTests
{
    private ShopClient SignedIn(string user) => Shop(user, Roles.Customer);

    private static async Task<Guid> Start(ShopClient shop) =>
        (await shop.Checkout.StartAsync(requestId: "s").ConfigureAwait(false)).Data?.Id
        ?? throw new InvalidOperationException("The checkout did not start.");

    [Test]
    public async Task Checkout_EveryStep_ReachesPlacing()
    {
        var ada = SignedIn("ada").Checkout;
        var id = await Start(SignedIn("ada"));

        await ada.SetLinesAsync(
            id,
            new LinesInput { Lines = [new CartLineInput { Sku = "MUG", Quantity = 2 }] },
            requestId: "a"
        );
        await ada.SetAddressAsync(id, new AddressInput { Address = "1 Main St" }, requestId: "b");
        await ada.ChoosePaymentAsync(
            id,
            new PaymentInput { PaymentToken = "tok_visa" },
            requestId: "c"
        );
        var placed = await ada.PlaceOrderAsync(id, requestId: "d");

        placed.Data.NotNull().State.Should().Be(CheckoutMachineState.Placing);
    }

    [Test]
    public async Task SetAddress_EmptyCart_IsRefusedWithTheReason()
    {
        var ada = SignedIn("ada");
        var id = await Start(ada);

        var refused = await ada.Checkout.SetAddressAsync(
            id,
            new AddressInput { Address = "1 Main St" },
            requestId: "a"
        );

        var problem = refused.Data.NotNull().Problem.NotNull();
        problem.Code.Should().Be(RefusalCode.GuardFailed);
        problem.Message.Should().Be("Put something in the cart and give an address to send it to.");
    }

    [Test]
    public async Task AnotherCustomer_CannotReachTheCheckout()
    {
        var id = await Start(SignedIn("ada"));

        var hers = await SignedIn("grace")
            .Checkout.SetLinesAsync(id, new LinesInput { Lines = [] }, requestId: "a");

        hers.Data?.State.Should().BeNull("a checkout is its owner's");
    }
}

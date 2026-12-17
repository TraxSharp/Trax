using ShopfrontPlain.Couriers;

namespace ShopfrontPlain.Tests.Fulfilment;

// The fake courier at once, counting the labels it is asked for.
internal sealed class CountingCourier : ICourier
{
    private readonly FakeCourier courier = new() { QuoteTime = TimeSpan.Zero };

    public int LabelsAskedFor { get; private set; }

    public Task<CourierRates> Rates(CancellationToken cancellationToken) =>
        courier.Rates(cancellationToken);

    public Task<string> BuyLabel(Guid orderId, decimal price, CancellationToken cancellationToken)
    {
        LabelsAskedFor++;
        return courier.BuyLabel(orderId, price, cancellationToken);
    }
}

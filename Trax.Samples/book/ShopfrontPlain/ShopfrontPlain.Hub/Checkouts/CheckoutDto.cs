namespace ShopfrontPlain.Checkouts;

public sealed record CheckoutDto(
    Guid Id,
    int Revision,
    string State,
    CheckoutContextDto Context,
    DateTime? DueAt,
    DateTime Created,
    IReadOnlyList<string> AvailableEvents,
    Guid? InvokedRunId
)
{
    public static CheckoutDto From(Checkout c) =>
        new(
            c.Id,
            c.Revision,
            c.State.ToString(),
            new CheckoutContextDto(c.Lines, c.Address, c.PaymentToken, c.OrderId, c.ParcelId),
            c.DueAt,
            c.CreatedAt,
            [.. CheckoutRules.AvailableEvents(c.State).Select(e => e.ToString())],
            c.InvokedRunId
        );
}

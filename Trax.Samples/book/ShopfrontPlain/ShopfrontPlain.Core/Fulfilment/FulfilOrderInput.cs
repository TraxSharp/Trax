namespace ShopfrontPlain.Fulfilment;

// What fulfilling an order needs: which order, and how many items to pack.
public sealed record FulfilOrderInput(Guid OrderId, int Items)
{
    // The name of the queued run, which the worker's fulfilment takes.
    public const string RunName = "FulfilOrder";
}

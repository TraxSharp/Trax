using ShopfrontPlain.Warehouse;

namespace ShopfrontPlain.Tests.Fulfilment;

// Answers at once, and fails the first packing as a dead worker would leave it.
internal sealed class FlakyWarehouse : IWarehouse
{
    public int Packed { get; private set; }

    private bool failed;

    public Task<Box> ChooseBox(int items, CancellationToken cancellationToken) =>
        Task.FromResult(new Box("Large", 3m));

    public Task Pack(
        Guid orderId,
        int items,
        string trackingNumber,
        CancellationToken cancellationToken
    )
    {
        if (!failed)
        {
            failed = true;
            throw new TimeoutException("The packing station did not answer.");
        }
        Packed++;
        return Task.CompletedTask;
    }
}

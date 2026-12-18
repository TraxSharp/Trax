using ShopfrontPlain.Refunds;

namespace ShopfrontPlain.Tests.Refunds;

// The real reader, counting how often it is asked.
internal sealed class CountingReader : IReturnReader
{
    public int Asked { get; private set; }

    public Task<ReturnReading> Read(
        string reason,
        decimal paid,
        CancellationToken cancellationToken
    )
    {
        Asked++;
        return new ReturnReader().Read(reason, paid, cancellationToken);
    }
}

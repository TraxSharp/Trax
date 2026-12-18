using System.Collections.Concurrent;

namespace ShopfrontPlain.Payments;

// Declines one test token, as real providers' test modes do, and times out on every fifth charge.
public sealed class FakePaymentProvider : IPaymentProvider, IRefundProvider
{
    public const string DeclinedToken = "tok_chargeDeclined";

    private readonly ConcurrentDictionary<string, ChargeResult> byKey = new(StringComparer.Ordinal);
    private int charges;
    private int refunds;

    public Task<ChargeResult> Charge(
        string customerId,
        string paymentToken,
        decimal amount,
        string? idempotencyKey,
        CancellationToken cancellationToken
    )
    {
        if (idempotencyKey is not null && byKey.TryGetValue(idempotencyKey, out var earlier))
            return Task.FromResult(earlier);

        if (string.Equals(paymentToken, DeclinedToken, StringComparison.Ordinal))
            throw new PaymentDeclinedException("The card was declined.");

        if (Interlocked.Increment(ref charges) % 5 == 0)
            throw new TimeoutException("The payment provider did not answer.");

        var transactionId = $"tx_{Guid.NewGuid():N}"[..11];
        var charge = new ChargeResult(
            transactionId,
            $"https://pay.example/receipts/{transactionId}?key={Guid.NewGuid():N}"
        );
        if (idempotencyKey is not null)
            byKey[idempotencyKey] = charge;
        return Task.FromResult(charge);
    }

    // Set it, and the next refund times out the way a slow provider does, without refunding.
    public bool NextRefundTimesOut { get; set; }

    public Task<string> Refund(
        string transactionId,
        decimal amount,
        CancellationToken cancellationToken
    )
    {
        if (NextRefundTimesOut)
        {
            NextRefundTimesOut = false;
            throw new TimeoutException("The payment provider did not answer.");
        }

        Interlocked.Increment(ref refunds);
        return Task.FromResult($"re_{Guid.NewGuid():N}"[..11]);
    }

    // How many refunds were made, for the tests.
    public int Refunds => Volatile.Read(ref refunds);
}

---
title: "16.1 Refunds and email"
description: "Chapter 16 of the Trax book, section 1: Refunds and email."
type: tutorial
area: general
parent: "16. Refunding a return"
grand_parent: The Trax book
nav_order: 1
snippet_context: none
follows: book/checks-in-parallel-and-resuming/test-it
---

# 16.1 Refunds and email

The refund needs two things the shop does not have yet: a way to give money back, and a way to tell
the customer. Both are fakes, as the payment provider and the supplier are. Each can be told to
fail once, which is how this chapter makes a refund fail on purpose.

Refunds get an interface of their own rather than a member on `IPaymentProvider`. The checkout only
charges, and its tests' scripted provider stays as it is.

`Shopfront.Core/Payments/IRefundProvider.cs`:

```csharp compile=app file=Shopfront.Core/Payments/IRefundProvider.cs
namespace Shopfront.Payments;

// Gives back part or all of a charge the payment provider took.
public interface IRefundProvider
{
    // Returns the provider's id for the refund.
    Task<string> Refund(string transactionId, decimal amount, CancellationToken cancellationToken);
}
```

The fake provider takes refunds too, and counts them, so a test can tell one refund from two.

`Shopfront.Core/Payments/FakePaymentProvider.cs`:

```csharp compile=app file=Shopfront.Core/Payments/FakePaymentProvider.cs
using System.Collections.Concurrent;

namespace Shopfront.Payments;

public class FakePaymentProvider : IPaymentProvider, IRefundProvider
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
```

`Shopfront.Core/Mail/ICustomerMailer.cs`:

```csharp compile=app file=Shopfront.Core/Mail/ICustomerMailer.cs
namespace Shopfront.Mail;

// Emails a customer, by the id their orders carry.
public interface ICustomerMailer
{
    Task Send(string customerId, string message, CancellationToken cancellationToken);
}
```

`Shopfront.Core/Mail/FakeCustomerMailer.cs`:

```csharp compile=app file=Shopfront.Core/Mail/FakeCustomerMailer.cs
namespace Shopfront.Mail;

// Writes each email to the log. A real shop sends it.
public class FakeCustomerMailer(ILogger<FakeCustomerMailer> logger) : ICustomerMailer
{
    // Set it, and the next email fails the way an unreachable mail server does.
    public bool NextSendFails { get; set; }

    public Task Send(string customerId, string message, CancellationToken cancellationToken)
    {
        if (NextSendFails)
        {
            NextSendFails = false;
            throw new HttpRequestException("The mail server did not answer.");
        }

        logger.LogInformation("Email to {CustomerId}: {Message}", customerId, message);
        return Task.CompletedTask;
    }
}
```

- **`NextRefundTimesOut`** throws a `TimeoutException`, which the shop's failure classifier from
  chapter 10 already calls transient. The refund is not made.
- **`NextSendFails`** throws the `HttpRequestException` an unreachable mail server gives. The
  classifier has no rule for it, so it stays unclassified, and the scheduler retries it all the
  same.
- **Neither is reachable from outside.** They are for tests and for the recordings on the website.
  A switch over HTTP, as the worker has for the supplier, would let anyone break refunds.

The registration comes in [16.4](/docs/book/refunding-a-return/schedule-it), with the rest.

## SDK Reference

> [Failure classification](/docs/effect/failure-classification) | [AddShopfront](/docs/book/does-this-order-look-like-fraud/register-shopfront-in-one-place)

---

Next: [16.2 The questions](/docs/book/refunding-a-return/the-questions)

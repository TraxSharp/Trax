---
title: "16.6 Test it"
description: "Chapter 16 of the Trax book, section 6: Test it."
type: tutorial
area: general
parent: "16. Refunding a return"
grand_parent: The Trax book
nav_order: 6
snippet_context: none
follows: book/refunding-a-return/when-it-fails
---

# 16.6 Test it

The return reader is a plain class, tested on its own: the answer each kind of reason gets.

`tests/Shopfront.Tests/UnitTests/ReturnReaderTests.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/UnitTests/ReturnReaderTests.cs
using Shopfront.Returns;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Core.Decisions;

namespace Shopfront.Tests.UnitTests;

[TestFixture]
public class ReturnReaderTests
{
    private static async Task<(string Fault, double PayNow)> Read(string reason, decimal paid)
    {
        var refund = new RefundCase(Guid.Empty, "TraxJwt:ada", reason, paid, "tx_test");
        var result = await new ReturnReader().Decide(
            new DecisionRequest(
                "Shopfront.Trains.RefundReturn.IRefundReturnTrain",
                refund,
                [
                    new ChoiceQuestion(
                        QuestionKey.For<WhatWentWrong>(),
                        "Why is the customer sending this order back?",
                        []
                    ),
                    new YesNoQuestion(
                        QuestionKey.For<RefundWithoutACheck>(),
                        "Can this refund be paid without a person checking it first?",
                        Yes: null,
                        No: null
                    ),
                ]
            ),
            CancellationToken.None
        ).ConfigureAwait(false);
        var fault = (ChoiceAnswer)result.Answers[QuestionKey.For<WhatWentWrong>()];
        var payNow = (YesNoAnswer)result.Answers[QuestionKey.For<RefundWithoutACheck>()];
        return (fault.Choice, payNow.Probability);
    }

    [Test]
    public async Task Decide_BrokenAndSmall_IsOurMistake_PaidNow()
    {
        var (fault, payNow) = await Read("It arrived broken", 24m);

        fault.Should().Be(nameof(WhatWentWrong.OurMistake));
        payNow.Should().BeGreaterThanOrEqualTo(0.8);
    }

    [Test]
    public async Task Decide_ChangedMind_IsChangedMind()
    {
        var (fault, _) = await Read("I changed my mind", 24m);

        fault.Should().Be(nameof(WhatWentWrong.ChangedMind));
    }

    [Test]
    public async Task Decide_OverAHundred_WaitsForAPerson()
    {
        var (_, payNow) = await Read("It arrived broken", 240m);

        payNow.Should().BeLessThan(0.8);
    }
}
```

The train is tested whole, in memory, with the fakes. The input carries the amount, so it needs no
database. One test per path: our mistake, a change of mind, and a refund too large to pay without
a person.

`tests/Shopfront.Tests/IntegrationTests/RefundReturnTrainTests.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/IntegrationTests/RefundReturnTrainTests.cs
using Microsoft.Extensions.DependencyInjection;
using Shopfront.Extensions;
using Shopfront.Payments;
using Shopfront.Staff;
using Shopfront.Trains.RefundReturn;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Core.Extensions;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Mediator.Extensions;
using Trax.Mediator.Services.TrainBus;

namespace Shopfront.Tests.IntegrationTests;

// The refund run on its own, in memory, with no database: each answer the return reader gives, and where it leads.
// The retries, the replayed answers and the checkpoint are the scheduler's, and the recorder in
// book/ShopfrontRecordings runs them against the hub and the worker.
[TestFixture]
public class RefundReturnTrainTests
{
    private const string AdasOrder = "5d0c4b1e-8f8a-4c39-9a51-3e1f0b6f2a10";
    private ServiceProvider? _provider;
    private readonly List<string> _toStaff = [];

    [SetUp]
    public void BuildTheContainer()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddShopfront(TestDatabase.ConnectionString);
        services.AddSingleton<IStaffNotifier>(new ListStaffNotifier(_toStaff));
        services.AddTrax(trax =>
            trax.AddEffects(effects => effects.UseInMemory())
                .AddMediator(typeof(IRefundReturnTrain).Assembly)
        );
        _provider = services.BuildServiceProvider();
        _toStaff.Clear();
    }

    [TearDown]
    public async ValueTask DisposeTheContainer()
    {
        if (_provider is not null)
            await _provider.DisposeAsync().ConfigureAwait(false);
    }

    private Task<RefundOutcome> Refund(string reason, decimal paid) =>
        _provider
            .NotNull()
            .GetRequiredService<ITrainBus>()
            .RunAsync<RefundOutcome>(
                new RefundReturnInput
                {
                    OrderId = AdasOrder,
                    CustomerId = "TraxJwt:ada",
                    Reason = reason,
                    Paid = paid,
                    TransactionId = "tx_test",
                }
            );

    private FakePaymentProvider Payments =>
        _provider.NotNull().GetRequiredService<FakePaymentProvider>();

    [Test]
    public async Task RunAsync_ItArrivedBroken_RefundsEverything()
    {
        var outcome = await Refund("It arrived broken", paid: 24.00m);

        outcome.Refunded.Should().BeTrue();
        outcome.Amount.Should().Be(24.00m);
        Payments.Refunds.Should().Be(1);
    }

    [Test]
    public async Task RunAsync_SheChangedHerMind_KeepsTheReturnPostage()
    {
        var outcome = await Refund("I changed my mind", paid: 24.00m);

        outcome.Refunded.Should().BeTrue();
        outcome.Amount.Should().Be(19.05m);
    }

    [Test]
    public async Task RunAsync_ALargeRefund_WaitsForStaff()
    {
        var outcome = await Refund("It arrived broken", paid: 240.00m);

        outcome.Refunded.Should().BeFalse();
        Payments.Refunds.Should().Be(0);
        _toStaff.Should().ContainSingle().Which.Should().Contain("waits for a person");
    }

    private sealed class ListStaffNotifier(List<string> messages) : IStaffNotifier
    {
        public Task Notify(string message, CancellationToken cancellationToken)
        {
            messages.Add(message);
            return Task.CompletedTask;
        }
    }
}
```

The retries, the replayed answers and the checkpoint belong to the scheduler and the worker, so
they are tested against the hub and the worker together, by the recorder that makes the website's
copy (`Trax.Samples/book/ShopfrontRecordings`). It fails when the retry asks again, when the last
retry runs more than the email, or when more than one refund is made.

```bash
dotnet test
```

## SDK Reference

> [IDecider](/docs/sdk-reference/train-methods/i-decider) | [Decide](/docs/sdk-reference/train-methods/decide)

---

Next: [17. A generated client](/docs/book/a-generated-client)

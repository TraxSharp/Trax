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

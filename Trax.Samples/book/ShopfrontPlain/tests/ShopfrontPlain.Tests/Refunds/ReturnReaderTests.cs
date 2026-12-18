using ShopfrontPlain.Refunds;

namespace ShopfrontPlain.Tests.Refunds;

[TestFixture]
public class ReturnReaderTests
{
    private static Task<ReturnReading> Read(string reason, decimal paid) =>
        new ReturnReader().Read(reason, paid, CancellationToken.None);

    [Test]
    public async Task Read_BrokenAndSmall_IsOurMistake_PaidNow()
    {
        var reading = await Read("It arrived broken", 24m);

        reading.Fault.Should().Be(WhatWentWrong.OurMistake);
        reading.PayNow.Should().BeGreaterThanOrEqualTo(RefundRunner.PayNowAtLeast);
    }

    [Test]
    public async Task Read_ChangedMind_IsChangedMind() =>
        (await Read("I changed my mind", 24m)).Fault.Should().Be(WhatWentWrong.ChangedMind);

    [Test]
    public async Task Read_OverAHundred_WaitsForAPerson() =>
        (await Read("It arrived broken", 240m))
            .PayNow.Should()
            .BeLessThan(RefundRunner.PayNowAtLeast);
}

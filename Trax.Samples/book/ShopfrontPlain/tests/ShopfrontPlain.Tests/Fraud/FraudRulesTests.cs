using ShopfrontPlain.Fraud;

namespace ShopfrontPlain.Tests.Fraud;

[TestFixture]
public class FraudRulesTests
{
    [TestCase("99.99", true, 0.0)]
    [TestCase("100.00", true, 1.0)]
    [TestCase("500.00", false, 0.0)]
    public async Task Live_HoldsFirstOrdersFrom100(decimal total, bool firstOrder, double yes) =>
        (
            await FraudRules
                .Live()
                .LooksFraudulent(new OrderRisk("ada", total, firstOrder), CancellationToken.None)
        )
            .Should()
            .Be(yes);

    [TestCase("59.99", true, 0.0)]
    [TestCase("60.00", true, 1.0)]
    public async Task Stricter_HoldsFirstOrdersFrom60(decimal total, bool firstOrder, double yes) =>
        (
            await new StricterFraudRules().LooksFraudulent(
                new OrderRisk("ada", total, firstOrder),
                CancellationToken.None
            )
        )
            .Should()
            .Be(yes);
}

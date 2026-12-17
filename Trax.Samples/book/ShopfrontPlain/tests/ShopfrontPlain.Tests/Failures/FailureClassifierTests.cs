using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Failures;
using ShopfrontPlain.Payments;
using ShopfrontPlain.PlaceOrder;
using ShopfrontPlain.Suppliers;

namespace ShopfrontPlain.Tests.Failures;

[TestFixture]
public class FailureClassifierTests
{
    private static IEnumerable<TestCaseData> Cases()
    {
        yield return new TestCaseData(
            new OrderRefusedException("CAP is out of stock."),
            FailureClass.Permanent
        );
        yield return new TestCaseData(new TimeoutException(), FailureClass.Transient);
        yield return new TestCaseData(
            new SupplierUnavailableException("Down."),
            FailureClass.Transient
        );
        yield return new TestCaseData(new DbUpdateConcurrencyException(), FailureClass.Conflict);
        yield return new TestCaseData(new PaymentDeclinedException("Declined."), null);
        yield return new TestCaseData(new InvalidOperationException(), null);
    }

    [TestCaseSource(nameof(Cases))]
    public void Classify_Exception_GivesItsClass(Exception exception, FailureClass? expected) =>
        FailureClassifier.Classify(exception).Should().Be(expected);
}

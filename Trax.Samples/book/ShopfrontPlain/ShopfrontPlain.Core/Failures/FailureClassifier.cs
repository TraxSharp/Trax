using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.PlaceOrder;
using ShopfrontPlain.Suppliers;

namespace ShopfrontPlain.Failures;

// Recorded on every failed run and step, for staff to read.
public static class FailureClassifier
{
    public static FailureClass? Classify(Exception exception) =>
        exception switch
        {
            // A message for the customer: the same order fails the same way however often it runs.
            OrderRefusedException => FailureClass.Permanent,
            // The provider did not answer this time; it may next time.
            TimeoutException => FailureClass.Transient,
            // Another order changed the stock first; trying again reads the new stock.
            DbUpdateConcurrencyException => FailureClass.Conflict,
            // The supplier's feed is down; it comes back.
            SupplierUnavailableException => FailureClass.Transient,
            _ => null,
        };
}

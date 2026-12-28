using ShopfrontPlain.Fraud;

namespace ShopfrontPlain.Tests.PlaceOrder;

// Answers the fraud question with what the test says, and keeps every risk it was asked about.
internal sealed class ScriptedFraudDecider(double yes) : IFraudDecider
{
    public List<OrderRisk> Requests { get; } = [];

    public Task<double> LooksFraudulent(OrderRisk risk, CancellationToken cancellationToken)
    {
        Requests.Add(risk);
        return Task.FromResult(yes);
    }
}

namespace ShopfrontPlain.Fraud;

// A rule is always certain: yes is 1 when it holds and 0 when it does not.
public class RuleFraudDecider(Func<OrderRisk, bool> rule) : IFraudDecider
{
    public Task<double> LooksFraudulent(OrderRisk risk, CancellationToken cancellationToken) =>
        Task.FromResult(rule(risk) ? 1.0 : 0.0);
}

namespace ShopfrontPlain.Fraud;

// Does this order look like a stolen card being used? Answers how likely yes is, from 0 to 1.
public interface IFraudDecider
{
    Task<double> LooksFraudulent(OrderRisk risk, CancellationToken cancellationToken);
}

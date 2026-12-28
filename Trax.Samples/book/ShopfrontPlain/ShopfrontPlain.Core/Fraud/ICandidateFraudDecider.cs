namespace ShopfrontPlain.Fraud;

// A decider asked beside the live one on every order, whose answer is recorded and never acted on.
public interface ICandidateFraudDecider : IFraudDecider;

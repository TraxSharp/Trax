namespace ShopfrontPlain.Fraud;

// Holds first orders from 60. Asked beside the live rule, never acted on.
public sealed class StricterFraudRules()
    : RuleFraudDecider(risk => risk.FirstOrder && risk.Total >= 60m),
        ICandidateFraudDecider;

namespace ShopfrontPlain.Fraud;

public static class FraudRules
{
    // A stolen card's first use is usually its largest: hold first orders of 100 or more.
    public static IFraudDecider Live() =>
        new RuleFraudDecider(risk => risk.FirstOrder && risk.Total >= 100m);
}

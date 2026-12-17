namespace ShopfrontPlain.Fraud;

// What the live decider said and whether the order is held on it, and what the candidate said and
// whether it agreed: null when it failed or was too slow.
public sealed record FraudDecision(double Yes, bool Hold, double? ShadowYes, bool? ShadowAgrees)
{
    public string Track => Hold ? "Yes" : "No";
}

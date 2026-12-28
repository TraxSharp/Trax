namespace ShopfrontPlain.Fraud;

// What the fraud question is asked about.
public sealed record OrderRisk(string CustomerId, decimal Total, bool FirstOrder);

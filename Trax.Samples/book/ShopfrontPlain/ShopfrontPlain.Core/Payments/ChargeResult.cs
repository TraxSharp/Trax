namespace ShopfrontPlain.Payments;

public sealed record ChargeResult(string TransactionId, string ReceiptUrl);

namespace ShopfrontPlain.PlaceOrder;

// The receipt link opens the receipt for anyone holding it, so the run's record leaves it out.
public sealed record Payment(string TransactionId, decimal Amount, string ReceiptUrl);

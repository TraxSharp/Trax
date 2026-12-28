namespace ShopfrontPlain.PlaceOrder;

// An order refused with a message for the customer, such as "CAP is out of stock."
public sealed class OrderRefusedException(string message) : Exception(message);
